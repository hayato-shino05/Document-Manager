using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Helpers;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// G8 のデータ原子性と契約の証明。DeleteCollection のトランザクション、パス競合の解決、
/// 受信箱の insert 対 race、ClearDocumentPath の NULL 正規化、restore ロールバックの表面化。
/// </summary>
public sealed class Phase15DataContractTests : DatabaseTestBase
{
    private SqliteConnection OpenRaw()
    {
        var connection = new SqliteConnection(Db.ConnectionString);
        connection.Open();
        return connection;
    }

    [Fact]
    public void DeleteCollection_WhenCollectionDeleteFails_RollsBackItemDeletion()
    {
        Assert.True(Db.InsertDocumentWithCatalogs(new StudyDocument { Name = "Keep me" }));
        var documentId = Repo.GetAll().Single().Id;
        var collectionId = Db.CreateCollection("Atomic collection");
        Assert.True(Db.AddDocumentToCollection(collectionId, documentId));

        using (var connection = OpenRaw())
        using (var trigger = connection.CreateCommand())
        {
            trigger.CommandText =
                $"CREATE TRIGGER fail_collection_delete BEFORE DELETE ON collections WHEN OLD.id = {collectionId} " +
                "BEGIN SELECT RAISE(ABORT, 'simulated collection delete failure'); END;";
            trigger.ExecuteNonQuery();
        }

        try
        {
            Assert.Throws<SqliteException>(() => Db.DeleteCollection(collectionId));

            using var connection = OpenRaw();
            using var collectionCommand = connection.CreateCommand();
            collectionCommand.CommandText = "SELECT COUNT(*) FROM collections WHERE id = @id";
            collectionCommand.Parameters.AddWithValue("@id", collectionId);
            Assert.Equal(1L, (long)collectionCommand.ExecuteScalar()!);

            using var itemsCommand = connection.CreateCommand();
            itemsCommand.CommandText = "SELECT COUNT(*) FROM collection_items WHERE collection_id = @id";
            itemsCommand.Parameters.AddWithValue("@id", collectionId);
            Assert.Equal(1L, (long)itemsCommand.ExecuteScalar()!);
        }
        finally
        {
            using var connection = OpenRaw();
            using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TRIGGER IF EXISTS fail_collection_delete";
            drop.ExecuteNonQuery();
        }
    }

    [Fact]
    public void UpdateDocumentPath_ToPathOwnedByAnotherDocument_ReturnsFalseWithoutThrowing()
    {
        Assert.True(Db.InsertDocumentWithCatalogs(new StudyDocument { Name = "First", FilePath = "C:/phase15/first.pdf" }));
        Assert.True(Db.InsertDocumentWithCatalogs(new StudyDocument { Name = "Second", FilePath = "C:/phase15/second.pdf" }));
        var second = Repo.GetAll().Single(d => d.Name == "Second");

        Assert.False(Db.UpdateDocumentPath(second.Id, "C:/phase15/first.pdf"));
        Assert.Equal("C:/phase15/second.pdf", Db.GetDocumentById(second.Id)!.FilePath);
    }

    [Fact]
    public void ClearDocumentPath_StoresNullInsteadOfEmptyString()
    {
        Assert.True(Db.InsertDocumentWithCatalogs(new StudyDocument { Name = "Has path", FilePath = "C:/phase15/clear.pdf" }));
        var id = Repo.GetAll().Single().Id;

        Assert.True(Db.ClearDocumentPath(id));

        using var connection = OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT file_path FROM documents WHERE id = @id";
        command.Parameters.AddWithValue("@id", id);
        var stored = command.ExecuteScalar();
        Assert.True(stored is null or DBNull, $"expected NULL file_path, got '{stored}'");
    }

    [Fact]
    public void ImportInboxAdd_EmptyMetadataIsStoredAsNull()
    {
        var item = new ImportInboxItem
        {
            SourcePath = "C:/phase15/metadata.pdf",
            DisplayName = "metadata",
            State = ImportInboxState.Pending,
            Subject = string.Empty,
            Type = "   "
        };

        new ImportInboxRepository(Db).Add(item);

        using var connection = OpenRaw();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT subject, type FROM import_inbox WHERE id = @id";
        command.Parameters.AddWithValue("@id", item.Id);
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.True(reader.IsDBNull(0));
        Assert.True(reader.IsDBNull(1));
    }

    [Fact]
    public async Task ImportInboxAdd_ConcurrentWritersOfSameSource_DoNotThrowAndReturnSameRow()
    {
        var repository = new ImportInboxRepository(Db);
        var failures = new List<Exception>();
        var returnedIds = new List<(int First, int Second)>();

        for (var iteration = 0; iteration < 25; iteration++)
        {
            var path = $"C:/phase15/race-{iteration}.pdf";
            using var barrier = new Barrier(4);
            var ids = new int[4];
            // 4 つの書き込みを同時に開始し、各 Add の検索と挿入が交錯できるようにする。
            // Add に到達した側は、2067 の競合を表面化させずに勝者の行を返さなければならない。
            // インデックス自体は、兄弟の raw-writer テストが決定的に固定する。
            var tasks = Enumerable.Range(0, 4).Select(index => Task.Run(() =>
            {
                try
                {
                    var item = new ImportInboxItem
                    {
                        SourcePath = index % 2 == 0 ? path : path.ToUpperInvariant(),
                        DisplayName = $"race-{index}",
                        State = ImportInboxState.Pending
                    };
                    barrier.SignalAndWait();
                    ids[index] = repository.Add(item);
                }
                catch (Exception exception)
                {
                    lock (failures)
                        failures.Add(exception);
                }
            })).ToArray();

            await Task.WhenAll(tasks);
            returnedIds.Add((ids[0], ids[1]));
            Assert.Equal(ids[0], ids[2]);
            Assert.Equal(ids[0], ids[3]);
        }

        Assert.Empty(failures);
        Assert.Equal(25, repository.GetAll(includeProcessed: true).Count);
        Assert.All(returnedIds, pair => Assert.Equal(pair.First, pair.Second));
    }

    [Fact]
    public void ImportInboxSourcePath_UniqueIndexRejectsDuplicateThatBypassesLookup()
    {
        // Add の復旧分岐は、このインデックスが検索／挿入の競合を制約エラーに変えるためだけに
        // 存在する。それが無ければ重複が静かに蓄積してしまう。
        using var first = OpenRaw();
        using var second = OpenRaw();
        Execute(first, "C:/phase15/dup.pdf");
        var duplicate = Assert.Throws<SqliteException>(() => Execute(second, "C:/PHASE15/DUP.PDF"));
        Assert.Equal(2067, duplicate.SqliteExtendedErrorCode);

        static void Execute(SqliteConnection connection, string path)
        {
            using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT INTO import_inbox(source_path, display_name, state) VALUES(@path, 'dup', 'Pending')";
            command.Parameters.AddWithValue("@path", path);
            command.ExecuteNonQuery();
        }
    }
}

/// <summary>AddEdit と Import が共有するパス競合の解決（配線は Phase 15 の対象ファイル範囲外）。</summary>
public sealed class Phase15PathConflictTests : DatabaseTestBase
{
    [Fact]
    public void FindDocumentPathConflict_ClassifiesActiveDeletedAndFreePaths()
    {
        Assert.True(Db.InsertDocumentWithCatalogs(new StudyDocument { Name = "Active", FilePath = "C:/phase15/active.pdf" }));
        Assert.True(Db.InsertDocumentWithCatalogs(new StudyDocument { Name = "In bin", FilePath = "C:/phase15/bin.pdf" }));
        var inBinId = Repo.GetAll().Single(d => d.Name == "In bin").Id;
        Assert.True(Db.DeleteDocument(inBinId));

        Assert.Equal(DocumentPathConflict.DuplicateActive, Db.FindDocumentPathConflict("C:/phase15/active.pdf"));
        Assert.Equal(DocumentPathConflict.DuplicateInBin, Db.FindDocumentPathConflict("C:/phase15/bin.pdf"));
        Assert.Equal(DocumentPathConflict.Ok, Db.FindDocumentPathConflict("C:/phase15/free.pdf"));
        Assert.Equal(DocumentPathConflict.Ok, Db.FindDocumentPathConflict(null));
        Assert.Equal(DocumentPathConflict.Ok, Db.FindDocumentPathConflict("   "));
    }

    [Fact]
    public void FindDocumentPathConflict_ExcludingOwnDocument_IsOk()
    {
        Assert.True(Db.InsertDocumentWithCatalogs(new StudyDocument { Name = "Self", FilePath = "C:/phase15/self.pdf" }));
        var id = Repo.GetAll().Single().Id;

        Assert.Equal(DocumentPathConflict.DuplicateActive, Db.FindDocumentPathConflict("C:/phase15/self.pdf"));
        Assert.Equal(DocumentPathConflict.Ok, Db.FindDocumentPathConflict("C:/phase15/self.pdf", excludeDocumentId: id));
    }
}

/// <summary>Restore 失敗の表面化: 失敗したロールバックは黙って false を返すのではなく、別の結果として扱う。</summary>
public sealed class Phase15RestoreOutcomeTests : IDisposable
{
    private readonly string _candidatePath =
        Path.Combine(Path.GetTempPath(), $"sdm_phase15_{Guid.NewGuid():N}.db");

    public Phase15RestoreOutcomeTests() => File.WriteAllBytes(_candidatePath, [0x00]);

    public void Dispose()
    {
        try { File.Delete(_candidatePath); } catch { /* ベストエフォート */ }
    }

    [Fact]
    public void Restore_WhenRollbackFails_ReturnsDedicatedErrorKey()
    {
        var service = new VersionedBackupService(new RollbackFailingRepository(), new InMemorySettingsService());

        var outcome = service.Restore(_candidatePath);

        Assert.False(outcome.Success);
        Assert.Equal("RC_ErrorRestoreRollbackFailed", outcome.ErrorKey);
    }

    private sealed class RollbackFailingRepository : IFileIntegrityRepository
    {
        public string DatabasePath => Path.Combine(Path.GetTempPath(), "phase15.db");
        public bool UpdateDocumentPath(int id, string newPath) => true;
        public bool ClearDocumentPath(int id) => true;
        public bool BackupDatabase(string destPath, bool overwrite) => true;
        public bool CanRestoreDatabase(string sourcePath) => true;
        public bool RestoreDatabase(string sourcePath)
            => throw new DatabaseRestoreRollbackFailedException(
                "simulated rollback failure",
                new IOException("simulated replace failure"),
                "C:/rollback-copy.db");
    }
}
