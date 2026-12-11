using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Data.Helpers;
using StudyDocumentManager.Data.Services;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// PR #88 review findings [11][12][28][29][30][57][58] and the CrashLogger
/// inner-exception chain used by [8].
/// </summary>
public sealed class AddEditPathConflictErrorTests
{
    [Fact]
    public async Task Save_WhenPathLookupThrows_ShowsSaveErrorInsteadOfEscaping()
    {
        var dialog = new RecordingDialogService();
        var navigation = new StubNavigationService();
        var model = new AddEditModel(
            new ThrowingPathLookupRepository(),
            new EmptyCategoryRepository(),
            dialog,
            new StubFileDialogService(),
            navigation,
            new PassthroughLocalization())
        {
            Name = "Conflict probe"
        };

        var exception = await Record.ExceptionAsync(() => model.SaveCommand.ExecuteAsync(null));

        Assert.Null(exception);
        Assert.Contains(dialog.Timeline, entry => entry.StartsWith("error|", StringComparison.Ordinal)
            && entry.EndsWith("|AddEdit_SaveError", StringComparison.Ordinal));
        Assert.Empty(navigation.Navigated);
    }

    private sealed class ThrowingPathLookupRepository : IDocumentRepository
    {
        public List<StudyDocument> GetAll() => [];
        public StudyDocument? GetById(int id) => null;
        public DocumentPathConflict FindPathConflict(string? filePath, int? excludeDocumentId = null)
            => throw new InvalidOperationException("lookup failed");
        public List<StudyDocument> Search(string keyword) => [];
        public List<StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [];
        public bool Add(StudyDocument document) => false;
        public bool AddWithCatalogs(StudyDocument document) => false;
        public bool Update(StudyDocument document) => false;
        public bool Delete(int id) => false;
        public List<string> GetDistinctSubjects() => [];
        public List<string> GetDistinctTypes() => [];
        public List<string> GetDistinctTags() => [];
        public List<StudyDocument> GetUpcomingDeadlines(int days) => [];
        public List<StudyDocument> GetOverdueDocuments() => [];
        public void EnsureSubjectExists(string subject) { }
        public void EnsureTypeExists(string type) { }
    }

    private sealed class EmptyCategoryRepository : ICategoryRepository
    {
        public List<string> GetAllSubjects() => [];
        public List<string> GetAllTypes() => [];
        public List<(string Name, int Count)> GetSubjectsWithCount() => [];
        public List<(string Name, int Count)> GetTypesWithCount() => [];
        public bool AddSubject(string name) => false;
        public bool AddType(string name) => false;
        public bool UpdateSubjectName(string oldName, string newName) => false;
        public bool UpdateTypeName(string oldName, string newName) => false;
        public bool DeleteDocumentsBySubject(string subjectName) => false;
        public bool DeleteDocumentsByType(string typeName) => false;
        public int GetTotalDocumentCount() => 0;
    }

    private sealed class PassthroughLocalization : ILocalizationService
    {
        public string this[string key] => key;
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) { }
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
    }
}

public sealed class DocumentPathConflictNullTests : DatabaseTestBase
{
    [Fact]
    public void FindDocumentPathConflict_TreatsNullIsDeletedAsActive()
    {
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(Db.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "INSERT INTO documents (name, file_path, is_deleted) VALUES ('Legacy', 'C:/phase88/null.pdf', NULL)";
            command.ExecuteNonQuery();
        }

        Assert.Equal(DocumentPathConflict.DuplicateActive, Db.FindDocumentPathConflict("C:/phase88/null.pdf"));
    }
}

public sealed class CrashLoggerInnerExceptionTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"sdm_crash_inner_{Guid.NewGuid():N}");

    public CrashLoggerInnerExceptionTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        CrashLogger.SetLogDirectory(null);
        try { Directory.Delete(_directory, recursive: true); }
        catch { /* best effort cleanup */ }
    }

    [Fact]
    public void Log_WrapperException_KeepsInnerTypeMessageAndStack()
    {
        CrashLogger.SetLogDirectory(_directory);
        Exception inner;
        try
        {
            throw new IOException("root-cause-marker");
        }
        catch (Exception caught)
        {
            inner = caught;
        }

        CrashLogger.Log("rollback", new InvalidOperationException("wrapper-marker", inner));

        var text = File.ReadAllText(CrashLogger.LogPath);
        Assert.Contains("wrapper-marker", text);
        Assert.Contains("IOException", text);
        Assert.Contains("root-cause-marker", text);
    }

    [Fact]
    public void ProductionLog_ErrorWithWrapper_PersistsInnerCause()
    {
        CrashLogger.SetLogDirectory(_directory);
        var log = new CrashLog();

        log.Error("restore failed", new InvalidOperationException("outer", new IOException("inner-cause-xyz")));

        Assert.Contains("inner-cause-xyz", File.ReadAllText(CrashLogger.LogPath));
    }
}

public sealed class VersionedBackupRestoreFailureLogTests
{
    [Fact]
    public void Restore_WhenRepositoryReturnsFalse_LogsErrorAndReturnsFailure()
    {
        var candidate = Path.Combine(Path.GetTempPath(), $"sdm_phase88_{Guid.NewGuid():N}.db");
        File.WriteAllBytes(candidate, [0x00]);
        try
        {
            var log = new FakeLog();
            var service = new VersionedBackupService(new FalseRestoreRepository(), new InMemorySettingsService(), log);

            var outcome = service.Restore(candidate);

            Assert.False(outcome.Success);
            Assert.Equal("RC_ErrorRestoreFailed", outcome.ErrorKey);
            Assert.Contains(log.Entries, entry => entry.Level == "Error" && entry.Message.Contains("restore failed"));
        }
        finally
        {
            File.Delete(candidate);
        }
    }

    private sealed class FalseRestoreRepository : IFileIntegrityRepository
    {
        public string DatabasePath => Path.Combine(Path.GetTempPath(), "phase88_live.db");
        public bool UpdateDocumentPath(int id, string newPath) => true;
        public bool ClearDocumentPath(int id) => true;
        public bool BackupDatabase(string destPath, bool overwrite) => true;
        public bool CanRestoreDatabase(string sourcePath) => true;
        public bool RestoreDatabase(string sourcePath) => false;
    }
}

public sealed class RecycleBinSingleNotificationTests
{
    [Fact]
    public void Model_HasNoToastChannel_SoSuccessUsesOnlyTheDialog()
    {
        var fieldTypes = typeof(RecycleBinModel)
            .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Select(field => field.FieldType)
            .ToList();
        var constructorTypes = typeof(RecycleBinModel).GetConstructors()
            .SelectMany(constructor => constructor.GetParameters())
            .Select(parameter => parameter.ParameterType)
            .ToList();

        Assert.DoesNotContain(typeof(IToastService), fieldTypes);
        Assert.DoesNotContain(typeof(IToastService), constructorTypes);
    }

    [Fact]
    public async Task RestoreSuccess_ShowsExactlyOneSuccessMessage()
    {
        var document = new StudyDocument { Id = 1, Name = "Deleted" };
        var dialog = new CountingDialogService();
        var model = new RecycleBinModel(new SingleDocumentRecycleBin(document), dialog, new KeyLocalization())
        {
            SelectedDocument = document
        };

        await model.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.MessageCount);
    }

    [Fact]
    public async Task EmptyTrashSuccess_ShowsExactlyOneSuccessMessage()
    {
        var dialog = new CountingDialogService();
        var model = new RecycleBinModel(
            new SingleDocumentRecycleBin(new StudyDocument { Id = 1, Name = "Deleted" }),
            dialog,
            new KeyLocalization());

        await model.EmptyTrashCommand.ExecuteAsync(null);

        Assert.Equal(1, dialog.MessageCount);
    }

    private sealed class SingleDocumentRecycleBin(StudyDocument document) : IRecycleBinRepository
    {
        private readonly List<StudyDocument> _documents = [document];
        public List<StudyDocument> GetDeletedDocuments() => _documents.ToList();
        public bool RestoreDocument(int id) => _documents.RemoveAll(item => item.Id == id) > 0;
        public bool PermanentDeleteDocument(int id) => _documents.RemoveAll(item => item.Id == id) > 0;
        public int EmptyRecycleBin()
        {
            var count = _documents.Count;
            _documents.Clear();
            return count;
        }
        public int GetDeletedDocumentCount() => _documents.Count;
    }

    private sealed class CountingDialogService : IDialogService
    {
        public int MessageCount { get; private set; }
        public Task ShowMessageAsync(string title, string message)
        {
            MessageCount++;
            return Task.CompletedTask;
        }
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(true);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(true);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class KeyLocalization : ILocalizationService
    {
        public string this[string key] => key;
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) { }
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
    }
}

public sealed class DuplicateDetectionContractTests : DatabaseTestBase
{
    [Fact]
    public void Constructor_DuplicateReviewService_HasNoDefaultValue()
    {
        var constructor = Assert.Single(typeof(DuplicateDetectionModel).GetConstructors());
        var parameter = constructor.GetParameters()
            .Single(item => item.ParameterType == typeof(IDuplicateReviewService));

        Assert.False(parameter.HasDefaultValue);
        Assert.False(parameter.IsOptional);
    }

    [Fact]
    public void DetectDuplicates_AlwaysProducesMatchDescription()
    {
        var service = new DuplicateReviewService(Db, new LocalizationService());

        var groups = service.DetectDuplicates(
        [
            new StudyDocument { Id = 1, Name = "Same", FilePath = "C:/phase88/one.pdf" },
            new StudyDocument { Id = 2, Name = "Same", FilePath = "C:/phase88/two.pdf" }
        ]);

        var group = Assert.Single(groups);
        Assert.False(string.IsNullOrWhiteSpace(group.MatchDescription));
    }

    [Fact]
    public void DuplicateReviewServiceConstructor_Localization_HasNoDefaultValue()
    {
        var constructor = Assert.Single(typeof(DuplicateReviewService).GetConstructors());
        var parameter = constructor.GetParameters()
            .Single(item => item.ParameterType == typeof(ILocalizationService));

        Assert.False(parameter.HasDefaultValue);
        Assert.False(parameter.IsOptional);
    }
}
