using Avalonia.Controls;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Dashboard の P1 (F2 インライン改名) / P2 (44px タッチターゲット) / P3 (画像サムネイル) の検証。
/// </summary>
public sealed class DashboardInlineRenameTests
{
    // ── P1: インライン改名 ──

    [Fact]
    public async Task RenameDocument_EnterCommitsThroughRepositoryUpdate()
    {
        var doc = new StudyDocument { Id = 1, Name = "Old Name", FilePath = "C:\\docs\\a.pdf" };
        var repo = new RecordingDocRepo([]);
        var model = CreateModel(repo);
        model.Initialize();
        repo.Documents.Add(doc);

        await model.RenameDocumentCommand.ExecuteAsync(new DashboardModel.RenameDocumentRequest(doc, "New Name"));
        await Task.Delay(200); // LoadData() 内の非同期後処理を待つ

        Assert.Single(repo.Updated);
        Assert.Equal("New Name", repo.Updated[0].Name);
        Assert.Equal("New Name", doc.Name);
    }

    [Fact]
    public async Task RenameDocument_EscapeDoesNotCallRepository()
    {
        var doc = new StudyDocument { Id = 1, Name = "Keep Me" };
        var repo = new RecordingDocRepo([doc]);
        var model = CreateModel(repo);
        model.Initialize();

        // キャンセル相当: 同名のまま呼ばれても Update されない
        await model.RenameDocumentCommand.ExecuteAsync(new DashboardModel.RenameDocumentRequest(doc, "Keep Me"));

        Assert.Empty(repo.Updated);
        Assert.Equal("Keep Me", doc.Name);
    }

    [Fact]
    public async Task RenameDocument_EmptyName_ShowsErrorAndDoesNotUpdate()
    {
        var doc = new StudyDocument { Id = 1, Name = "Original" };
        var repo = new RecordingDocRepo([doc]);
        var dialog = new RecordingDialogService();
        var model = CreateModel(repo, dialog);
        model.Initialize();

        await model.RenameDocumentCommand.ExecuteAsync(new DashboardModel.RenameDocumentRequest(doc, "   "));

        Assert.Empty(repo.Updated);
        Assert.Contains(dialog.Timeline, t => t.StartsWith("error|"));
    }

    [Fact]
    public async Task RenameDocument_DuplicateName_ShowsErrorAndDoesNotUpdate()
    {
        var doc = new StudyDocument { Id = 1, Name = "Alpha" };
        var other = new StudyDocument { Id = 2, Name = "Beta" };
        var repo = new RecordingDocRepo([other]);
        var dialog = new RecordingDialogService();
        var model = CreateModel(repo, dialog);
        model.Initialize();
        repo.Documents.Add(doc);

        await model.RenameDocumentCommand.ExecuteAsync(new DashboardModel.RenameDocumentRequest(doc, "Beta"));

        Assert.Empty(repo.Updated);
        Assert.Contains(dialog.Timeline, t => t.StartsWith("error|"));
    }

    [Fact]
    public async Task RenameDocument_RepositoryFails_RestoresOriginalName()
    {
        var doc = new StudyDocument { Id = 1, Name = "Original" };
        var repo = new RecordingDocRepo([]) { UpdateResult = false };
        var dialog = new RecordingDialogService();
        var model = CreateModel(repo, dialog);
        model.Initialize();
        repo.Documents.Add(doc);

        await model.RenameDocumentCommand.ExecuteAsync(new DashboardModel.RenameDocumentRequest(doc, "Changed"));

        Assert.Equal("Original", doc.Name);
        Assert.Contains(dialog.Timeline, t => t.StartsWith("error|"));
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void F2_OnDocumentGrid_EntersEditModeOnNameColumn()
    {
        var doc = new StudyDocument { Id = 1, Name = "Doc A", FilePath = "C:\\docs\\a.pdf" };
        var repo = new RecordingDocRepo([doc]);
        var model = CreateModel(repo);
        var view = new StudyDocumentManager.Views.Dashboard { DataContext = model };
        var window = new Avalonia.Controls.Window { Content = view, Width = 1280, Height = 800 };
        try
        {
            window.Show();
            model.Initialize();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var grid = view.FindControl<DataGrid>("dgvDocuments")!;
            Assert.NotNull(grid);
            grid.ItemsSource = model.Documents;
            grid.SelectedItem = doc;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            // F2 キー押下で Name 列の編集が開始される
            grid.RaiseEvent(new Avalonia.Input.KeyEventArgs
            {
                Key = Avalonia.Input.Key.F2,
                RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent,
                Source = grid
            });
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.Equal(grid.Columns[0], grid.CurrentColumn);
        }
        finally
        {
            window.Close();
        }
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void NameColumn_HasCellEditingTemplate_ForInlineRename()
    {
        var view = new StudyDocumentManager.Views.Dashboard();
        var grid = view.FindControl<DataGrid>("dgvDocuments")!;

        var nameColumn = Assert.IsType<DataGridTemplateColumn>(grid.Columns[0]);
        Assert.Equal("Name", nameColumn.SortMemberPath);
        Assert.NotNull(nameColumn.CellEditingTemplate);
    }

    // ── P2: タッチターゲット 44px ──

    [Fact]
    public void Dashboard_MainControls_UseStandardHeightToken()
    {
        var xaml = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "Dashboard.axaml"));

        // ツールバーとステータスバーの主要コントロールは他画面と同じ HeightControl を使う
        foreach (var id in new[]
        {
            "Dashboard_SearchInput", "Dashboard_Search", "Dashboard_ToggleAdvancedFilter",
            "Dashboard_ApplyFilter", "Dashboard_ClearFilter", "Dashboard_BtnRecentQuickAccess",
            "Dashboard_QuickRefresh", "Dashboard_QuickUpcoming", "Dashboard_QuickOverdue",
            "Dashboard_QuickCopyPath", "Dashboard_QuickOpenFolder", "Dashboard_QuickAbout"
        })
        {
            var idx = xaml.IndexOf($"AutomationId=\"{id}\"", StringComparison.Ordinal);
            Assert.True(idx >= 0, $"AutomationId {id} not found");
            var start = xaml.LastIndexOf('<', idx);
            var end = xaml.IndexOf('>', idx);
            var tag = xaml[start..end];
            // Button/TextBox のタグ内に標準の HeightControl が含まれること
            Assert.Contains("HeightControl", tag, StringComparison.Ordinal);
        }

        // ComboBox は Name 属性で特定
        foreach (var name in new[] { "cboSubject", "cboType", "cboStatus" })
        {
            var idx = xaml.IndexOf($"Name=\"{name}\"", StringComparison.Ordinal);
            Assert.True(idx >= 0, $"control {name} not found");
            var start = xaml.LastIndexOf('<', idx);
            var end = xaml.IndexOf('>', idx);
            var tag = xaml[start..end];
            Assert.Contains("HeightControl", tag, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ColorTokens_DefinesHeightControlXl44()
    {
        var tokens = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Themes", "ColorTokens.axaml"));
        Assert.Contains("x:Key=\"HeightControlXl\">44<", tokens, StringComparison.Ordinal);
    }

    // ── P3: 画像サムネイル ──

    [Fact]
    public void FileTypeDetector_ImageExtensions_DetectAsImage()
    {
        Assert.Equal("Image", FileTypeDetector.DetectFromPath(@"C:\photos\a.png"));
        Assert.Equal("Image", FileTypeDetector.DetectFromPath(@"C:\photos\b.JPG"));
        Assert.Equal("PDF", FileTypeDetector.DetectFromPath(@"C:\docs\a.pdf"));
    }

    [Fact]
    public async Task PreviewThumbnail_NonImageDocument_IsNull()
    {
        var doc = new StudyDocument { Id = 1, Name = "Doc", FilePath = @"C:\docs\a.pdf" };
        var model = CreateModel(new RecordingDocRepo([doc]));
        model.SelectedDocument = doc;

        await Task.Delay(100); // 非同期読み込み待ち
        Assert.Null(model.PreviewThumbnail);
    }

    [Fact]
    public async Task PreviewThumbnail_BrokenImageFile_FallsBackToNull()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"sdm_broken_{Guid.NewGuid():N}.png");
        await File.WriteAllTextAsync(tempFile, "not a real png");
        try
        {
            var doc = new StudyDocument { Id = 1, Name = "Broken", FilePath = tempFile };
            var model = CreateModel(new RecordingDocRepo([doc]));
            model.SelectedDocument = doc;

            // 壊れたファイルでも例外は投げない
            await Task.Delay(300);
            Assert.Null(model.PreviewThumbnail);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public async Task PreviewThumbnail_ValidImageFile_LoadsBitmap()
    {
        // headless 環境で Skia による PNG デコードが可能な最小の PNG (1x1 透過)
        var pngBytes = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        var tempFile = Path.Combine(Path.GetTempPath(), $"sdm_img_{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(tempFile, pngBytes);
        try
        {
            var doc = new StudyDocument { Id = 1, Name = "Pic", FilePath = tempFile };
            var model = CreateModel(new RecordingDocRepo([doc]));
            model.SelectedDocument = doc;

            var loaded = await WaitForAsync(() => model.PreviewThumbnail != null, TimeSpan.FromSeconds(5));
            Assert.True(loaded, "PreviewThumbnail was not loaded for a valid image file");
            Assert.True(model.PreviewThumbnail!.Size.Height <= 100);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    // ── helpers ──

    private static DashboardModel CreateModel(IDocumentRepository repo, IDialogService? dialog = null)
        => new(
            repo,
            new StubRecycleRepo(),
            new StubCategoryRepo(),
            new StubCollectionRepo(),
            new StubRecentRepo(),
            dialog ?? new RecordingDialogService(),
            new StubFileDialogService(),
            new StubCustomDialogService(),
            new StubNavigationService(),
            new StubClipboardService(),
            new StubProcessLauncherService(),
            new StubExportService(),
            new StubBackupService(),
            new NoopArchiveService(),
            new StubLocalizationService());

    private static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(20);
        }
        return condition();
    }

    private static string GetSourceFilePath(params string[] pathSegments)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return Path.Combine(directory.FullName, Path.Combine(pathSegments));
        }
        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }

    private sealed class RecordingDocRepo(List<StudyDocument> documents) : IDocumentRepository
    {
        public List<StudyDocument> Documents { get; } = documents;
        public List<StudyDocument> Updated { get; } = [];
        public bool UpdateResult { get; set; } = true;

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
        public bool Update(StudyDocument document)
        {
            Updated.Add(document);
            return UpdateResult;
        }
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
}
