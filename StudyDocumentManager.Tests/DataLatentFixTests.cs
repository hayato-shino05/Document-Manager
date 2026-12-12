using System.Diagnostics;
using System.Globalization;
using Microsoft.Data.Sqlite;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Data.Helpers;
using StudyDocumentManager.Data.Repositories;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// docs/qa/audit-core-data.md の C-01 から C-14 のうち、Core/Data 側で修正した
/// latent defect の回帰証明。各テストは修正前の実装で失敗する条件を固定する。
/// </summary>
public sealed class DataLatentFixTests : DatabaseTestBase
{
    [Fact]
    public void BackupDatabase_WhenDestinationCannotBeWritten_LogsFailureWithPath()
    {
        // 既存ディレクトリをバックアップ先に指定すると File.Move が必ず失敗する。
        var blocker = Path.Combine(Path.GetTempPath(), $"sdm_backup_blocker_{Guid.NewGuid():N}");
        Directory.CreateDirectory(blocker);
        var log = new RecordingLog();
        var helper = new DatabaseHelper(log: log);
        helper.SetDatabasePath(DbPath);

        try
        {
            var result = helper.BackupDatabase(blocker, overwrite: true);

            Assert.False(result);
            var error = Assert.Single(log.Errors);
            Assert.Contains(blocker, error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(error.Exception);
        }
        finally
        {
            helper.CloseAllConnections();
            Directory.Delete(blocker, recursive: true);
        }
    }

    [Fact]
    public void BackupDatabase_WhenDestinationIsTheLiveDatabase_ReturnsFalseWithoutLogging()
    {
        // 同一ファイル拒否は「エラー」ではなく仕様上の拒否なので、ログに出さない。
        var log = new RecordingLog();
        var helper = new DatabaseHelper(log: log);
        helper.SetDatabasePath(DbPath);

        Assert.False(helper.BackupDatabase(DbPath, overwrite: true));
        Assert.Empty(log.Errors);
    }

    [Fact]
    public void RestoreDatabase_WhenCandidateIsInvalid_LogsRootCause()
    {
        var invalidCandidate = Path.Combine(Path.GetTempPath(), $"sdm_invalid_candidate_{Guid.NewGuid():N}.db");
        File.WriteAllText(invalidCandidate, "not a sqlite database");
        var log = new RecordingLog();
        var helper = new DatabaseHelper(log: log);
        helper.SetDatabasePath(DbPath);

        try
        {
            Assert.False(helper.RestoreDatabase(invalidCandidate));

            var error = Assert.Single(log.Errors);
            Assert.Contains(invalidCandidate, error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(error.Exception);
        }
        finally
        {
            helper.CloseAllConnections();
            File.Delete(invalidCandidate);
        }
    }

    [Fact]
    public void PathsReferToSameFile_ResolvesDirectoryJunction()
    {
        var root = Path.Combine(Path.GetTempPath(), $"sdm_junction_{Guid.NewGuid():N}");
        var realDirectory = Path.Combine(root, "real");
        var junctionDirectory = Path.Combine(root, "alias");
        Directory.CreateDirectory(realDirectory);
        var realFile = Path.Combine(realDirectory, "study.db");
        File.WriteAllText(realFile, "x");

        try
        {
            if (!TryCreateDirectoryJunction(junctionDirectory, realDirectory))
                return;

            Assert.True(DatabaseHelper.PathsReferToSameFile(
                realFile,
                Path.Combine(junctionDirectory, "study.db")));
            Assert.True(DatabaseHelper.PathsReferToSameFile(
                Path.Combine(junctionDirectory, "study.db"),
                realFile));
            Assert.False(DatabaseHelper.PathsReferToSameFile(
                realFile,
                Path.Combine(junctionDirectory, "other.db")));
        }
        finally
        {
            TryDeleteDirectory(junctionDirectory);
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public void PathsReferToSameFile_ReturnsFalseForDistinctFiles()
    {
        var first = Path.Combine(Path.GetTempPath(), $"sdm_first_{Guid.NewGuid():N}.db");
        var second = Path.Combine(Path.GetTempPath(), $"sdm_second_{Guid.NewGuid():N}.db");
        File.WriteAllText(first, "1");
        File.WriteAllText(second, "2");
        try
        {
            Assert.False(DatabaseHelper.PathsReferToSameFile(first, second));
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public void PathsReferToSameFile_HandlesMissingPathsWithoutThrowing()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"sdm_missing_{Guid.NewGuid():N}", "nested", "x.db");

        Assert.True(DatabaseHelper.PathsReferToSameFile(missing, missing));
        Assert.False(DatabaseHelper.PathsReferToSameFile(missing, missing + ".bak"));
    }

    [Fact]
    public async Task AddDocumentToCollection_ConcurrentAdds_InsertExactlyOnce()
    {
        Repo.Add(new StudyDocument { Name = "Concurrent" });
        var documentId = Repo.GetAll().Single().Id;
        var collectionId = Db.CreateCollection("Parallel");

        var successes = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => Task.Run(() => Db.AddDocumentToCollection(collectionId, documentId))));

        Assert.Equal(1, successes.Count(added => added));
        Assert.Single(Db.GetDocumentsInCollection(collectionId));
    }

    [Fact]
    public void GetCollectionDocumentCounts_MatchesActiveMembership()
    {
        var alpha = Db.CreateCollection("Alpha");
        var beta = Db.CreateCollection("Beta");
        var empty = Db.CreateCollection("Empty");
        Repo.Add(new StudyDocument { Name = "One" });
        Repo.Add(new StudyDocument { Name = "Two" });
        Repo.Add(new StudyDocument { Name = "Deleted" });
        var all = Repo.GetAll();
        var one = all.Single(document => document.Name == "One").Id;
        var two = all.Single(document => document.Name == "Two").Id;
        var deleted = all.Single(document => document.Name == "Deleted").Id;

        Db.AddDocumentToCollection(alpha, one);
        Db.AddDocumentToCollection(alpha, two);
        Db.AddDocumentToCollection(beta, two);
        Db.AddDocumentToCollection(beta, deleted);
        Repo.Delete(deleted);

        var counts = new CollectionRepository(Db).GetDocumentCounts();

        Assert.Equal(2, counts[alpha]);
        Assert.Equal(1, counts[beta]);
        Assert.False(counts.ContainsKey(empty));
        var expected = Db.GetCollections()
            .Where(collection => collection.ItemCount > 0)
            .ToDictionary(collection => collection.Id, collection => collection.ItemCount);
        Assert.Equal(expected, counts);
    }

    [Fact]
    public void BulkOperations_WithMoreThanSqliteVariableLimit_StillUpdateEveryRow()
    {
        // 旧 SQLite の 999 バインド変数上限を超える件数でも chunk 分割で完走することを示す。
        const int documentCount = 1200;
        var ids = new List<int>(documentCount);
        using (var connection = new SqliteConnection(Db.ConnectionString))
        {
            connection.Open();
            for (var index = 0; index < documentCount; index++)
            {
                using var command = connection.CreateCommand();
                command.CommandText = "INSERT INTO documents (name) VALUES (@name); SELECT last_insert_rowid();";
                command.Parameters.AddWithValue("@name", $"Bulk {index}");
                ids.Add(Convert.ToInt32(command.ExecuteScalar()));
            }
        }

        Assert.Equal(documentCount, Db.BulkUpdateSubject(ids, "Chunked"));
        Assert.Equal(documentCount, Db.BulkToggleImportant(ids, important: true));
        Assert.Equal(documentCount, Db.BulkUpdateStatus(ids, DocumentStatus.Completed));
        Assert.Equal(documentCount, Db.BulkSoftDelete(ids));
        Assert.Equal(documentCount, Db.PermanentlyDeleteDocuments(ids));
        Assert.Empty(Db.GetDeletedDocuments());
    }

    [Fact]
    public void ImportArchiveGraph_DeletedDocumentWithoutTimestamp_UsesSqliteClock()
    {
        var exportKey = DocumentExportKey.Create();
        var manifest = new DocumentArchiveManifest(
            DocumentArchiveManifest.CurrentSchemaVersion,
            [],
            [],
            [],
            [],
            [],
            []);
        var documents = new[]
        {
            new DocumentArchiveDocument(
                exportKey.Value,
                7,
                "Archived",
                string.Empty,
                string.Empty,
                string.Empty,
                string.Empty,
                DateTime.UtcNow,
                null,
                string.Empty,
                false,
                string.Empty,
                null,
                DocumentStatus.Unread,
                IsDeleted: true,
                DeletedAt: null)
        };

        var ids = Db.ImportArchiveGraph(manifest, documents);

        var imported = Repo.GetById(ids[exportKey.Value]);
        Assert.NotNull(imported);
        Assert.True(imported.IsDeleted);
        Assert.NotNull(imported.DeletedAt);
        Assert.InRange(imported.DeletedAt!.Value, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5));
    }

    [Fact]
    public void PurgeOldRows_UsesSqliteClockForCutoff()
    {
        var inbox = new ImportInboxRepository(Db);
        var stale = inbox.Add(new ImportInboxItem
        {
            SourcePath = Path.Combine(Path.GetTempPath(), $"sdm_stale_{Guid.NewGuid():N}.pdf"),
            DisplayName = "stale.pdf",
            State = ImportInboxState.Held
        });
        var fresh = inbox.Add(new ImportInboxItem
        {
            SourcePath = Path.Combine(Path.GetTempPath(), $"sdm_fresh_{Guid.NewGuid():N}.pdf"),
            DisplayName = "fresh.pdf",
            State = ImportInboxState.Held
        });
        AgeImportInboxRow(stale, DateTime.Now.AddDays(-40));

        Assert.Equal(1, inbox.PurgeOldRows(TimeSpan.FromDays(30)));
        Assert.Null(inbox.GetById(stale));
        Assert.NotNull(inbox.GetById(fresh));
    }

    [Fact]
    public void SaveOfficeMetadata_WritesUpdateTimestampWithSqliteClock()
    {
        Repo.Add(new StudyDocument { Name = "Office" });
        var documentId = Repo.GetAll().Single().Id;
        var repository = new OfficeMetadataRepository(Db);
        var before = ReadSqliteLocalNow();

        Assert.True(repository.Save(new OfficeDocumentMetadata
        {
            DocumentId = documentId,
            DocumentNumber = "NUM-1",
            ConfidentialityLevel = OfficeConfidentialityLevel.Internal,
            CreatedAt = DateTime.Now.AddDays(-2)
        }));

        var after = ReadSqliteLocalNow();
        var loaded = repository.GetByDocumentId(documentId);
        Assert.NotNull(loaded);
        Assert.InRange(loaded.UpdatedAt, before.AddMinutes(-1), after.AddMinutes(1));
    }

    [Fact]
    public void RunMigrations_PersistsSeedAndSchemaVersionInOneCommit()
    {
        // 新規 DB の migration 後、seed 済みカテゴリと schema_version が同時に存在する。
        var path = Path.Combine(Path.GetTempPath(), $"sdm_migrator_{Guid.NewGuid():N}.db");
        try
        {
            DatabaseMigrator.RunMigrations($"Data Source={path};Foreign Keys=True");

            using var connection = new SqliteConnection($"Data Source={path}");
            connection.Open();
            Assert.Equal("4", Scalar(connection, "SELECT value FROM app_settings WHERE key = 'schema_version'"));
            Assert.True(Convert.ToInt64(Scalar(connection, "SELECT COUNT(*) FROM categories WHERE name = 'Work'")) > 0);
            Assert.True(Convert.ToInt64(Scalar(connection, "SELECT COUNT(*) FROM document_types WHERE name = 'PDF'")) > 0);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void CrashLogger_RotationPreservesArchiveWhenLiveFileIsLockedByReader()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sdm_rotate_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            CrashLogger.SetLogDirectory(directory);
            CrashLogger.Log("seed", new InvalidOperationException("first"));
            var path = CrashLogger.LogPath;
            var seeded = File.ReadAllText(path);

            // FileShare.Read で開かれたファイルは Move できない（DELETE 共有なし）。
            // コピーへのフォールバックが crash.log.1 を残すことを固定する。
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                CrashLogger.Log("rotate", new InvalidOperationException(new string('x', (int)CrashLogger.MaxFileBytes)));
            }

            var archive = Path.Combine(directory, "crash.log.1");
            Assert.True(File.Exists(archive), "ローテーションは Move 失敗時にコピーで退避する必要がある。");
            Assert.Contains("[seed]", File.ReadAllText(archive));
            Assert.Equal(seeded, File.ReadAllText(archive));
        }
        finally
        {
            CrashLogger.SetLogDirectory(null);
            try { Directory.Delete(directory, recursive: true); } catch { /* 後片付け */ }
        }
    }

    private DateTime ReadSqliteLocalNow()
    {
        using var connection = new SqliteConnection(Db.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT datetime('now','localtime')";
        return DateTime.Parse((string)command.ExecuteScalar()!, CultureInfo.InvariantCulture);
    }

    private void AgeImportInboxRow(int id, DateTime timestamp)
    {
        using var connection = new SqliteConnection(Db.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE import_inbox SET updated_at = @timestamp WHERE id = @id";
        command.Parameters.AddWithValue("@timestamp", timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("@id", id);
        command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static bool TryCreateDirectoryJunction(string junctionPath, string targetPath)
    {
        if (!OperatingSystem.IsWindows())
            return false;

        var startInfo = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{targetPath}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var process = Process.Start(startInfo);
        if (process is null)
            return false;
        process.WaitForExit();
        return process.ExitCode == 0 && Directory.Exists(junctionPath);
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class RecordingLog : ILog
    {
        public List<(string Message, Exception? Exception)> Errors { get; } = [];

        public void Information(string message)
        {
        }

        public void Warning(string message, Exception? exception = null)
        {
        }

        public void Error(string message, Exception? exception = null)
            => Errors.Add((message, exception));
    }
}
