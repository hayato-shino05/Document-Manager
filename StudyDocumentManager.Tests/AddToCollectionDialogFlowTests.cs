using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Models.Items;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Add to Collection の単一ダイアログ化（ピッカー＋「新規作成」インライン入力）のフロー検証。
/// </summary>
public class AddToCollectionDialogFlowTests
{
    private static DashboardModel CreateModel(
        StudyDocument document,
        FlowCollectionRepository collectionRepo,
        FlowDialogService dialog,
        FlowCustomDialogService customDialog)
        => new(
            new FlowDocumentRepository([document]),
            new FlowRecycleBinRepository(),
            new FlowCategoryRepository(),
            collectionRepo,
            new FlowRecentFileRepository(),
            dialog,
            new FlowFileDialogService(),
            customDialog,
            new FlowNavigationService(),
            new FlowClipboardService(),
            new FlowProcessLauncherService(),
            new FlowExportService(),
            new FlowBackupService(),
            new StubLocalizationService())
        {
            SelectedDocument = document
        };

    [Fact]
    public async Task EmptyCatalog_StillOpensSinglePicker_AndNeverCallsShowInputAsync()
    {
        var document = new StudyDocument { Id = 1, Name = "Doc" };
        var collectionRepo = new FlowCollectionRepository();
        var dialog = new FlowDialogService();
        var customDialog = new FlowCustomDialogService { SelectCollectionResult = (-1, null) };
        var model = CreateModel(document, collectionRepo, dialog, customDialog);

        await model.AddToCollectionCommand.ExecuteAsync(null);

        Assert.Equal(1, customDialog.SelectCollectionCallCount);
        Assert.NotNull(customDialog.LastCollections);
        Assert.Empty(customDialog.LastCollections!); // コレクション0件でもピッカーは開く
        Assert.Null(dialog.LastInputLabel);           // 旧: 別ダイアログの ShowInputAsync は呼ばれない
        Assert.Empty(collectionRepo.CreatedNames);
    }

    [Fact]
    public async Task CreateNew_ValidName_CreatesCollectionThenAddsDocument()
    {
        var document = new StudyDocument { Id = 7, Name = "Report" };
        var collectionRepo = new FlowCollectionRepository();
        var dialog = new FlowDialogService();
        var customDialog = new FlowCustomDialogService
        {
            SelectCollectionResult = (SelectCollectionDialogState.CreateNewId, "  New Set  ")
        };
        var model = CreateModel(document, collectionRepo, dialog, customDialog);

        await model.AddToCollectionCommand.ExecuteAsync(null);

        Assert.Equal(["New Set"], collectionRepo.CreatedNames);
        Assert.Equal([(FlowCollectionRepository.NextCreatedId, document.Id)], collectionRepo.AddedDocuments);
        Assert.Equal("Dashboard_AddedToCollection", dialog.LastMessage);
    }

    [Fact]
    public async Task CreateNew_EmptyName_DoesNotCreate()
    {
        var document = new StudyDocument { Id = 8, Name = "Report" };
        var collectionRepo = new FlowCollectionRepository();
        var dialog = new FlowDialogService();
        var customDialog = new FlowCustomDialogService
        {
            SelectCollectionResult = (SelectCollectionDialogState.CreateNewId, "   ")
        };
        var model = CreateModel(document, collectionRepo, dialog, customDialog);

        await model.AddToCollectionCommand.ExecuteAsync(null);

        Assert.Empty(collectionRepo.CreatedNames);
        Assert.Empty(collectionRepo.AddedDocuments);
        Assert.Null(dialog.LastMessage);
    }

    [Fact]
    public async Task CreateNew_DuplicateName_ReportsErrorAndDoesNotCreate()
    {
        var document = new StudyDocument { Id = 9, Name = "Report" };
        var collectionRepo = new FlowCollectionRepository();
        collectionRepo.Seed((5, "Existing"));
        var dialog = new FlowDialogService();
        var customDialog = new FlowCustomDialogService
        {
            SelectCollectionResult = (SelectCollectionDialogState.CreateNewId, "existing") // 大文字小文字無視
        };
        var model = CreateModel(document, collectionRepo, dialog, customDialog);

        await model.AddToCollectionCommand.ExecuteAsync(null);

        Assert.Empty(collectionRepo.CreatedNames);
        Assert.Empty(collectionRepo.AddedDocuments);
        Assert.Equal("Collection_AlreadyExists", dialog.LastErrorMessageKey);
    }

    [Fact]
    public async Task ExistingCollection_AddsAsBefore()
    {
        var document = new StudyDocument { Id = 10, Name = "Report" };
        var collectionRepo = new FlowCollectionRepository();
        collectionRepo.Seed((3, "Math"));
        var dialog = new FlowDialogService();
        var customDialog = new FlowCustomDialogService { SelectCollectionResult = (3, null) };
        var model = CreateModel(document, collectionRepo, dialog, customDialog);

        await model.AddToCollectionCommand.ExecuteAsync(null);

        Assert.Empty(collectionRepo.CreatedNames);
        Assert.Equal([(3, document.Id)], collectionRepo.AddedDocuments);
        Assert.Equal("Dashboard_AddedToCollection", dialog.LastMessage);
    }

    // ─── State の検証ロジック ──────────────────────────────────

    [Fact]
    public void State_CreateNew_SelectEnablesConfirm()
    {
        var state = new SelectCollectionDialogState([(1, "Math", 0)], new StubLocalizationService());
        state.Select(SelectCollectionDialogState.CreateNewId);
        Assert.True(state.CanConfirm);
        Assert.Equal(-2, state.SelectedId);
    }

    [Fact]
    public void State_ValidateNewName_Empty_ReportsErrorAndBlocksConfirm()
    {
        var state = new SelectCollectionDialogState([(1, "Math", 0)], new StubLocalizationService());
        state.Select(SelectCollectionDialogState.CreateNewId);

        var error = state.ValidateNewName("   ");

        Assert.Equal("SelectCollection_NameRequired", error);
        Assert.Equal("SelectCollection_NameRequired", state.NewNameError);
        Assert.False(state.CanConfirm);
    }

    [Fact]
    public void State_ValidateNewName_Duplicate_ReportsErrorAndBlocksConfirm()
    {
        var state = new SelectCollectionDialogState([(1, "Math", 0)], new StubLocalizationService());
        state.Select(SelectCollectionDialogState.CreateNewId);

        var error = state.ValidateNewName("math");

        Assert.Equal("Collection_AlreadyExists", error);
        Assert.False(state.CanConfirm);
    }

    [Fact]
    public void State_ValidateNewName_Valid_ClearsErrorAndAllowsConfirm()
    {
        var state = new SelectCollectionDialogState([(1, "Math", 0)], new StubLocalizationService());
        state.Select(SelectCollectionDialogState.CreateNewId);
        state.ValidateNewName("   ");

        var error = state.ValidateNewName("  New One  ");

        Assert.Null(error);
        Assert.Null(state.NewNameError);
        Assert.True(state.CanConfirm);
        Assert.Equal("New One", state.NewCollectionName);
    }

    // ─── テストダブル ───────────────────────────────────────────

    private sealed class FlowCollectionRepository : ICollectionRepository
    {
        public const int NextCreatedId = 41;
        private readonly List<(int Id, string Name, string? Description, DateTime CreatedAt, int ItemCount)> _all = [];
        public List<string> CreatedNames { get; } = [];
        public List<(int CollectionId, int DocumentId)> AddedDocuments { get; } = [];

        public void Seed((int Id, string Name) item)
            => _all.Add((item.Id, item.Name, null, DateTime.UtcNow, 0));

        public List<(int Id, string Name, string? Description, DateTime CreatedAt, int ItemCount)> GetAll() => _all;
        public int Create(string name, string? description = null)
        {
            CreatedNames.Add(name);
            _all.Add((NextCreatedId, name, description, DateTime.UtcNow, 0));
            return NextCreatedId;
        }
        public bool Update(int id, string name, string? description = null) => true;
        public bool Delete(int id) => true;
        public List<StudyDocument> GetDocuments(int collectionId) => [];
        public bool AddDocument(int collectionId, int documentId)
        {
            AddedDocuments.Add((collectionId, documentId));
            return true;
        }
        public bool RemoveDocument(int collectionId, int documentId) => true;
    }

    private sealed class FlowDialogService : IDialogService
    {
        public string? LastMessage { get; private set; }
        public string? LastErrorMessageKey { get; private set; }
        public string? LastInputLabel { get; private set; }

        public Task ShowMessageAsync(string title, string message)
        {
            LastMessage = message;
            return Task.CompletedTask;
        }
        public Task ShowErrorAsync(string title, string message)
        {
            LastErrorMessageKey = message;
            return Task.CompletedTask;
        }
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(false);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false)
            => Task.FromResult(false);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "")
        {
            LastInputLabel = label;
            return Task.FromResult<string?>(null);
        }
    }

    private sealed class FlowCustomDialogService : ICustomDialogService
    {
        public (int SelectedId, string? NewCollectionName) SelectCollectionResult { get; set; } = (-1, null);
        public int SelectCollectionCallCount { get; private set; }
        public IList<(int Id, string Name, int DocCount)>? LastCollections { get; private set; }

        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory)
            => Task.FromResult<string?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(string documentName, IList<(int Id, string Name, int DocCount)> collections)
        {
            SelectCollectionCallCount++;
            LastCollections = collections;
            return Task.FromResult(SelectCollectionResult);
        }
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(string collectionName, IEnumerable<StudyDocument> allDocuments, IEnumerable<int> alreadyInCollection)
            => Task.FromResult<List<StudyDocument>?>(null);
        public Task<StudyDocumentManager.Core.DTOs.AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types)
            => Task.FromResult<StudyDocumentManager.Core.DTOs.AddDocumentDraft?>(null);
    }

    private sealed class FlowDocumentRepository : IDocumentRepository
    {
        private readonly List<StudyDocument> _docs;
        public FlowDocumentRepository(List<StudyDocument> docs) => _docs = docs;
        public List<StudyDocument> GetAll() => _docs;
        public StudyDocument? GetById(int id) => _docs.FirstOrDefault(d => d.Id == id);
        public List<StudyDocument> Search(string keyword) => _docs;
        public List<StudyDocument> Filter(string subject, string type) => _docs;
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => _docs;
        public bool Add(StudyDocument document) => true;
        public bool AddWithCatalogs(StudyDocument document) => true;
        public bool Update(StudyDocument document) => true;
        public bool Delete(int id) => true;
        public List<string> GetDistinctSubjects() => [];
        public List<string> GetDistinctTypes() => [];
        public List<string> GetDistinctTags() => [];
        public List<StudyDocument> GetUpcomingDeadlines(int days) => [];
        public List<StudyDocument> GetOverdueDocuments() => [];
        public void EnsureSubjectExists(string subject) { }
        public void EnsureTypeExists(string type) { }
    }

    private sealed class FlowRecycleBinRepository : IRecycleBinRepository
    {
        public List<StudyDocument> GetDeletedDocuments() => [];
        public bool RestoreDocument(int id) => true;
        public bool PermanentDeleteDocument(int id) => true;
        public int EmptyRecycleBin() => 0;
        public int GetDeletedDocumentCount() => 0;
    }

    private sealed class FlowCategoryRepository : ICategoryRepository
    {
        public List<string> GetAllSubjects() => [];
        public List<string> GetAllTypes() => [];
        public List<(string Name, int Count)> GetSubjectsWithCount() => [];
        public List<(string Name, int Count)> GetTypesWithCount() => [];
        public bool AddSubject(string name) => true;
        public bool AddType(string name) => true;
        public bool UpdateSubjectName(string oldName, string newName) => true;
        public bool UpdateTypeName(string oldName, string newName) => true;
        public bool DeleteDocumentsBySubject(string subjectName) => true;
        public bool DeleteDocumentsByType(string typeName) => true;
        public int GetTotalDocumentCount() => 0;
    }

    private sealed class FlowRecentFileRepository : IRecentFileRepository
    {
        public List<(int Id, string Name, string? Subject, string? Type, string? FilePath, DateTime OpenedAt)> GetAll() => [];
        public bool Add(int documentId) => true;
        public void Clear() { }
    }

    private sealed class FlowFileDialogService : IFileDialogService
    {
        public Task<string?> ShowOpenFileAsync(string title, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null) => Task.FromResult<string?>(null);
    }

    private sealed class FlowNavigationService : INavigationService
    {
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) { }
        public void NavigateTo(string viewKey, object? parameter) { }
        public void GoBack() { }
    }

    private sealed class FlowClipboardService : IClipboardService
    {
        public Task SetTextAsync(string text) => Task.CompletedTask;
    }

    private sealed class FlowProcessLauncherService : IProcessLauncherService
    {
        public void OpenFile(string filePath) { }
        public void OpenFolder(string folderPath) { }
        public void OpenUrl(string url) { }
        public void RevealInExplorer(string filePath) { }
    }

    private sealed class FlowExportService : IExportService
    {
        public Task<ExportResult> ExportCsvAsync(IReadOnlyList<StudyDocument> documents, string? suggestedFileName)
            => Task.FromResult(new ExportResult(false));
    }

    private sealed class FlowBackupService : IBackupService
    {
        public Task<(bool Success, string? Path, string? Error)> BackupAsync() => Task.FromResult<(bool Success, string? Path, string? Error)>((true, null, null));
        public Task<(bool Success, string? Error)> RestoreAsync() => Task.FromResult<(bool Success, string? Error)>((true, null));
    }
}
