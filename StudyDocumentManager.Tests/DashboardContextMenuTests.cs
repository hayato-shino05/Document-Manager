using System.Xml.Linq;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Dashboard の DataGrid コンテキストメニュー（12 項目）の構造検証:
/// AutomationId と順序の維持、ショートカット表示、ツールチップ、重要マークの動的ラベル、
/// 削除項目の danger treatment。
/// </summary>
public sealed class DashboardContextMenuTests
{
    private static readonly string[] ContextAutomationIds =
    [
        "Context_OpenFile",
        "Context_EditDocument",
        "Context_ChangeCategory",
        "Context_DeleteToTrash",
        "Context_CopyName",
        "Context_CopyPath",
        "Context_OpenFolder",
        "Context_EditTags",
        "Context_MarkImportant",
        "Context_PersonalNote",
        "Context_AddToCollection",
        "Context_RelatedDocuments"
    ];

    [Fact]
    public void ContextMenu_KeepsAllTwelveAutomationIdsInOrder()
    {
        var xaml = LoadDashboardXaml();
        var contextMenu = ExtractContextMenuBlock(xaml);

        var positions = new List<int>();
        foreach (var id in ContextAutomationIds)
        {
            var marker = $"AutomationProperties.AutomationId=\"{id}\"";
            var index = contextMenu.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(index >= 0, $"{id} がコンテキストメニューに存在しません");
            positions.Add(index);
        }

        Assert.Equal(positions.OrderBy(p => p), positions);
        Assert.DoesNotContain("Context_EditNotes", contextMenu);
    }

    [Fact]
    public void ContextMenu_OpenFileAndDeleteToTrash_ShowKeyboardGesture()
    {
        var contextMenu = ExtractContextMenuBlock(LoadDashboardXaml());

        var openFile = ExtractMenuItemBlock(contextMenu, "Context_OpenFile");
        Assert.Contains("InputGesture=\"Enter\"", openFile);

        var deleteItem = ExtractMenuItemBlock(contextMenu, "Context_DeleteToTrash");
        Assert.Contains("InputGesture=\"Delete\"", deleteItem);

        // 上記2項目以外にはショートカット表示を付けない
        foreach (var id in ContextAutomationIds.Where(id => id is not "Context_OpenFile" and not "Context_DeleteToTrash"))
            Assert.DoesNotContain("InputGesture=", ExtractMenuItemBlock(contextMenu, id));
    }

    [Fact]
    public void ContextMenu_AllTwelveItemsHaveToolTip()
    {
        var contextMenu = ExtractContextMenuBlock(LoadDashboardXaml());

        var itemBlocks = SplitMenuItemBlocks(contextMenu);
        Assert.Equal(12, itemBlocks.Count);
        foreach (var block in itemBlocks)
            Assert.Contains("ToolTip.Tip=\"{loc:Localize ", block);
    }

    [Fact]
    public void ContextMenu_MarkImportant_BindsDynamicHeader_DeleteToTrash_HasDangerClass()
    {
        var contextMenu = ExtractContextMenuBlock(LoadDashboardXaml());

        var markImportant = ExtractMenuItemBlock(contextMenu, "Context_MarkImportant");
        Assert.Contains("Header=\"{Binding $parent[UserControl].DataContext.ImportantToggleHeaderText}\"", markImportant);
        Assert.Contains("Command=\"{Binding $parent[UserControl].DataContext.ToggleImportantCommand}\"", markImportant);

        var deleteItem = ExtractMenuItemBlock(contextMenu, "Context_DeleteToTrash");
        Assert.Contains("Classes=\"danger\"", deleteItem);
        Assert.Contains("Command=\"{Binding $parent[UserControl].DataContext.DeleteDocumentCommand}\"", deleteItem);
    }

    [Fact]
    public void ImportantToggleHeaderText_SwitchesKeyBySelectedDocumentState()
    {
        var doc = new StudyDocument { Id = 1, Name = "Doc", IsImportant = false };
        var model = CreateModel(new RecordingDocRepo([doc]));

        Assert.Equal("Dashboard_CtxMarkImportant", model.ImportantToggleHeaderText);

        model.SelectedDocument = doc;
        Assert.Equal("Dashboard_CtxMarkImportant", model.ImportantToggleHeaderText);

        doc.IsImportant = true;
        model.SelectedDocument = null;
        model.SelectedDocument = doc;
        Assert.Equal("Dashboard_CtxUnmarkImportant", model.ImportantToggleHeaderText);
    }

    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.en.resx")]
    [InlineData("Strings.vi.resx")]
    [InlineData("Strings.zh.resx")]
    public void AllResourceFiles_ContainNewContextMenuKeys(string fileName)
    {
        var keys = LoadResourceKeys(fileName);
        string[] newKeys =
        [
            "Dashboard_CtxUnmarkImportant",
            "Dashboard_TipOpenFile",
            "Dashboard_TipEditDoc",
            "Dashboard_TipChangeCategory",
            "Dashboard_TipDeleteToTrash",
            "Dashboard_TipCopyName",
            "Dashboard_TipCopyPath",
            "Dashboard_TipOpenFolder",
            "Dashboard_TipEditTags",
            "Dashboard_TipMarkImportant",
            "Dashboard_TipPersonalNote",
            "Dashboard_TipAddToCollection",
            "Dashboard_TipRelatedDocs"
        ];
        foreach (var key in newKeys)
            Assert.True(keys.ContainsKey(key), $"{fileName} に {key} がありません");
    }

    // ── helpers ──

    private static string LoadDashboardXaml()
        => File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "Dashboard.axaml"));

    private static string ExtractContextMenuBlock(string xaml)
    {
        var start = xaml.IndexOf("<DataGrid.ContextMenu>", StringComparison.Ordinal);
        var end = xaml.IndexOf("</DataGrid.ContextMenu>", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "DataGrid.ContextMenu ブロックが見つかりません");
        return xaml[start..(end + "</DataGrid.ContextMenu>".Length)];
    }

    private static List<string> SplitMenuItemBlocks(string contextMenu)
    {
        var blocks = new List<string>();
        var index = 0;
        while (true)
        {
            var start = contextMenu.IndexOf("<MenuItem ", index, StringComparison.Ordinal);
            if (start < 0) break;
            var end = contextMenu.IndexOf("</MenuItem>", start, StringComparison.Ordinal);
            Assert.True(end > start, "MenuItem が閉じられていません");
            blocks.Add(contextMenu[start..(end + "</MenuItem>".Length)]);
            index = end + "</MenuItem>".Length;
        }
        return blocks;
    }

    private static string ExtractMenuItemBlock(string contextMenu, string automationId)
    {
        var marker = $"AutomationProperties.AutomationId=\"{automationId}\"";
        var block = SplitMenuItemBlocks(contextMenu)
            .FirstOrDefault(b => b.Contains(marker, StringComparison.Ordinal));
        Assert.NotNull(block);
        return block!;
    }

    private static Dictionary<string, string> LoadResourceKeys(string fileName)
    {
        var path = GetSourceFilePath("StudyDocumentManager", "Resources", fileName);
        var doc = XDocument.Load(path);
        return doc.Root!.Elements("data")
            .ToDictionary(
                d => d.Attribute("name")!.Value,
                d => d.Element("value")?.Value ?? string.Empty,
                StringComparer.Ordinal);
    }

    private static DashboardModel CreateModel(IDocumentRepository repo)
        => new(
            repo,
            new StubRecycleRepo(),
            new StubCategoryRepo(),
            new StubCollectionRepo(),
            new StubRecentRepo(),
            new RecordingDialogService(),
            new StubFileDialogService(),
            new StubCustomDialogService(),
            new StubNavigationService(),
            new StubClipboardService(),
            new StubProcessLauncherService(),
            new StubExportService(),
            new StubBackupService(),
            new NoopArchiveService(),
            new StubLocalizationService());

    private sealed class RecordingDocRepo(List<StudyDocument> documents) : IDocumentRepository
    {
        public List<StudyDocument> Documents { get; } = documents;

        public List<StudyDocument> GetAll() => [..Documents];
        public StudyDocument? GetById(int id) => Documents.FirstOrDefault(d => d.Id == id);
        public List<StudyDocument> Search(string keyword) => [];
        public List<StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [..Documents];
        public List<StudyDocument> SearchAdvancedWithNotes(string? keyword, string? subject, string? type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [..Documents];
        public List<StudyDocument> SearchAdvancedWithStatus(string? keyword, string? subject, string? type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant, string? status) => [..Documents];
        public IReadOnlyList<StudyDocument> FindActiveByName(string name)
            => Documents.Where(d => !d.IsDeleted && StudyDocument.NormalizeName(d.Name) == StudyDocument.NormalizeName(name)).ToList();
        public bool Add(StudyDocument document) => true;
        public bool AddWithCatalogs(StudyDocument document) => true;
        public bool Update(StudyDocument document) => true;
        public bool Delete(int id) => true;
        public List<string> GetDistinctSubjects() => [];
        public List<string> GetDistinctTypes() => [];
        public List<string> GetDistinctTags() => [];
        public List<StudyDocument> GetUpcomingDeadlines(int days) => [];
        public List<StudyDocument> GetOverdueDocuments() => [];
        public List<StudyDocument> GetUncategorizedDocuments() => [];
        public List<StudyDocument> GetDocumentsWithMissingMetadata() => [];
        public void EnsureSubjectExists(string subject) { }
        public void EnsureTypeExists(string type) { }
    }

    private sealed class StubRecycleRepo : IRecycleBinRepository
    {
        public List<StudyDocument> GetDeletedDocuments() => [];
        public int GetDeletedDocumentCount() => 0;
        public bool RestoreDocument(int id) => true;
        public bool PermanentDeleteDocument(int id) => true;
        public int EmptyRecycleBin() => 0;
    }

    private sealed class StubCategoryRepo : ICategoryRepository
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

    private sealed class StubCollectionRepo : ICollectionRepository
    {
        public List<(int Id, string Name, string? Description, DateTime CreatedAt, int ItemCount)> GetAll() => [];
        public int Create(string name, string? description = null) => 1;
        public bool Update(int id, string name, string? description = null) => true;
        public bool Delete(int id) => true;
        public List<StudyDocument> GetDocuments(int collectionId) => [];
        public bool AddDocument(int collectionId, int documentId) => true;
        public bool RemoveDocument(int collectionId, int documentId) => true;
    }

    private sealed class StubRecentRepo : IRecentFileRepository
    {
        public List<(int Id, string Name, string? Subject, string? Type, string? FilePath, DateTime OpenedAt)> GetAll() => [];
        public bool Add(int documentId) => true;
        public void Clear() { }
    }

    private sealed class StubFileDialogService : IFileDialogService
    {
        public Task<string?> ShowOpenFileAsync(string title, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null)
            => Task.FromResult<string?>(null);
    }

    private sealed class StubCustomDialogService : ICustomDialogService
    {
        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory)
            => Task.FromResult<string?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(string documentName, IList<(int Id, string Name, int DocCount)> collections)
            => Task.FromResult((-1, (string?)null));
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(
            string collectionName,
            IEnumerable<StudyDocument> allDocuments,
            IEnumerable<int> alreadyInCollection)
            => Task.FromResult<List<StudyDocument>?>(null);
        public Task<StudyDocumentManager.Core.DTOs.AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types)
            => Task.FromResult<StudyDocumentManager.Core.DTOs.AddDocumentDraft?>(null);
    }

    private sealed class StubExportService : IExportService
    {
        public Task<ExportResult> ExportCsvAsync(IReadOnlyList<StudyDocument> documents, string? suggestedFileName)
            => Task.FromResult(new ExportResult(true, null, 0));
    }

    private sealed class StubBackupService : IBackupService
    {
        public Task<(bool Success, string? Path, string? Error)> BackupAsync()
            => Task.FromResult((true, (string?)null, (string?)null));
        public Task<(bool Success, string? Error)> RestoreAsync()
            => Task.FromResult((true, (string?)null));
    }

    private sealed class StubLocalizationService : ILocalizationService
    {
        public string this[string key] => key;
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) { }
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
    }

    private static string GetSourceFilePath(params string[] pathSegments)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return Path.Combine(directory.FullName, Path.Combine(pathSegments));
        }

        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }
}
