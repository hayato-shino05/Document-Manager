using System.Collections.ObjectModel;
using System.Xml.Linq;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Batch Import 画面の Fluent 2 リデザイン契約。進捗バー、行ごとの結果アイコン、
/// 標準 empty-state、列ヘッダーのローカライズを固定する。
/// </summary>
public sealed class BatchImportFluent2Tests
{
    [Fact]
    public void View_ShowsDeterminateProgressBarBoundToProcessedAndTotal()
    {
        var xaml = ReadView();
        var progressIndex = xaml.IndexOf("AutomationProperties.AutomationId=\"BatchImport_Progress\"", StringComparison.Ordinal);

        Assert.True(progressIndex >= 0);
        var wrapIndex = xaml.IndexOf("<WrapPanel DockPanel.Dock=\"Bottom\"", progressIndex, StringComparison.Ordinal);

        Assert.True(wrapIndex > progressIndex);
        var progressBlock = xaml[progressIndex..wrapIndex];
        Assert.Contains("<ProgressBar", progressBlock);
        Assert.Contains("Value=\"{Binding ProcessedCount}\"", progressBlock);
        Assert.Contains("Maximum=\"{Binding TotalCount}\"", progressBlock);
    }

    [Fact]
    public void View_StatusColumn_ShowsPerRowOutcomeIcons()
    {
        var xaml = ReadView();

        Assert.Contains("Header=\"{loc:Localize BatchImport_ColStatus}\"", xaml);
        Assert.Contains("Source=\"{DynamicResource IconCheckSuccess}\"", xaml);
        Assert.Contains("Source=\"{DynamicResource IconCloseDanger}\"", xaml);
        Assert.Contains("Source=\"{DynamicResource IconInfo}\"", xaml);
    }

    [Fact]
    public void View_TextColumns_AreReadOnlyAndEmptyStateUsesSharedStyle()
    {
        var xaml = ReadView();

        // チェックボックス列は選択操作のため編集可能のまま、テキスト列のみ編集不可。
        Assert.Contains("Binding=\"{Binding FileType}\" Width=\"80\" MinWidth=\"80\" IsReadOnly=\"True\"", xaml);
        Assert.Contains("Binding=\"{Binding FileSizeMB, StringFormat=\\{0:F2\\} MB}\"", xaml);
        Assert.DoesNotContain("IsReadOnly=\"True\"\n                              GridLinesVisibility", xaml);
        Assert.Contains("Classes=\"empty-state\"", xaml);
        Assert.Contains("Classes=\"empty-state-icon\"", xaml);
        Assert.Contains("Classes=\"empty-state-text\"", xaml);
    }

    [Fact]
    public void View_TypeColumnHeader_DoesNotReuseFormLabelWithColon()
    {
        var xaml = ReadView();

        Assert.DoesNotContain("Header=\"{loc:Localize AddEdit_LblType}\"", xaml);
        Assert.Contains("Header=\"{loc:Localize BatchImport_ColType}\"", xaml);
    }

    [Fact]
    public void Resources_AllFourLocales_ContainNewColumnKeys()
    {
        foreach (var file in new[] { "Strings.resx", "Strings.en.resx", "Strings.vi.resx", "Strings.zh.resx" })
        {
            var keys = LoadResourceKeys(file);
            Assert.True(keys.Contains("BatchImport_ColType"), $"{file}: missing BatchImport_ColType");
            Assert.True(keys.Contains("BatchImport_ColStatus"), $"{file}: missing BatchImport_ColStatus");
            Assert.True(keys.Contains("BatchImport_ProgressSummary"), $"{file}: missing BatchImport_ProgressSummary");
            Assert.True(keys.Contains("BatchImport_EmptyStateCta"), $"{file}: missing BatchImport_EmptyStateCta");
        }
    }

    [Fact]
    public void Theme_DefinesDangerCloseIcon()
    {
        var appTheme = File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Themes", "AppTheme.axaml"));

        Assert.Contains("x:Key=\"IconCloseDanger\"", appTheme);
    }

    [Fact]
    public async Task Import_Outcomes_SetPerRowFlags()
    {
        var importer = new OutcomeImportService { FailC = true };
        var model = CreateModel(importer);
        model.Files = new ObservableCollection<FileImportItem>
        {
            new() { FileName = "A", FilePath = "A.pdf", FileType = "PDF" },
            new() { FileName = "B", FilePath = "B.pdf", FileType = "PDF" },
            new() { FileName = "C", FilePath = "C.pdf", FileType = "PDF" }
        };

        await model.ImportCommand.ExecuteAsync(null);

        Assert.True(model.Files[0].IsSucceeded);
        Assert.False(model.Files[0].IsSkipped);
        Assert.False(model.Files[0].IsFailed);
        Assert.True(model.Files[1].IsSkipped);
        Assert.False(model.Files[1].IsSucceeded);
        Assert.True(model.Files[2].IsFailed);
        Assert.False(model.Files[2].IsSucceeded);
    }

    [Fact]
    public async Task FreshImport_ClearsStalePerRowFlags()
    {
        var importer = new OutcomeImportService();
        var model = CreateModel(importer);
        model.Files = new ObservableCollection<FileImportItem>
        {
            new() { FileName = "A", FilePath = "A.pdf", FileType = "PDF", IsSucceeded = true },
            new() { FileName = "C", FilePath = "C.pdf", FileType = "PDF" }
        };

        importer.FailC = true;
        await model.ImportCommand.ExecuteAsync(null);

        Assert.True(model.Files[0].IsSucceeded);
        Assert.False(model.Files[0].IsFailed);
        Assert.True(model.Files[1].IsFailed);
        Assert.False(model.Files[1].IsSucceeded);
        Assert.False(model.Files[1].IsSkipped);
    }

    [Fact]
    public void ScanFolder_ResetsPerRowFlagsFromPreviousRun()
    {
        var model = CreateModel(new OutcomeImportService());
        var folder = Path.Combine(Path.GetTempPath(), $"sdm_batch_{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);

        try
        {
            model.Files = new ObservableCollection<FileImportItem>
            {
                new() { FileName = "stale", FilePath = Path.Combine(folder, "stale.pdf"), IsFailed = true, IsSucceeded = true, IsSkipped = true }
            };
            model.FolderPath = folder;

            model.ScanFolderCommand.Execute(null);

            foreach (var file in model.Files)
            {
                Assert.False(file.IsFailed);
                Assert.False(file.IsSucceeded);
                Assert.False(file.IsSkipped);
            }
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ProgressSummary_CombinesProcessedTotalAndFailedCounts()
    {
        var model = CreateModel(new OutcomeImportService());
        model.Files = new ObservableCollection<FileImportItem>
        {
            new() { FileName = "A", FilePath = "A.pdf", FileType = "PDF" }
        };
        model.TotalCount = 5;
        model.ProcessedCount = 2;
        model.FailedCount = 1;

        Assert.Equal("2 / 5 件 完了・失敗 1 件", model.ProgressSummary);
    }

    [Fact]
    public void View_FailureColumn_HasSortMemberPathForConditionalVisibility()
    {
        var xaml = ReadView();

        // Failure 列は code-behind が SortMemberPath で特定して表示切替する。
        Assert.Contains("SortMemberPath=\"FailureReason\"", xaml);
        Assert.Contains("Header=\"{loc:Localize BatchImport_ColFailure}\"", xaml);
    }

    [Fact]
    public void View_EmptyState_HasBrowseCta()
    {
        var xaml = ReadView();

        Assert.Contains("AutomationProperties.AutomationId=\"BatchImport_EmptyState_BrowseButton\"", xaml);
        Assert.Contains("Command=\"{Binding BrowseFolderCommand}\"", xaml);
    }

    private static BatchImportModel CreateModel(OutcomeImportService importer)
        => new(
            new RecordingDialogService(),
            new FakeFileDialogService(),
            new RecordingNavigationService(),
            new TestLocalizationService(),
            importer);

    private static string ReadView()
        => File.ReadAllText(GetSourceFilePath("StudyDocumentManager", "Views", "BatchImport.axaml"));

    private static SortedSet<string> LoadResourceKeys(string fileName)
    {
        var document = XDocument.Load(GetSourceFilePath("StudyDocumentManager", "Resources", fileName));
        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var element in document.Descendants())
        {
            if (element.Name.LocalName == "data")
            {
                var key = element.Attribute("name")?.Value;
                if (!string.IsNullOrEmpty(key))
                    keys.Add(key);
            }
        }

        return keys;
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

    private sealed class OutcomeImportService : IDroppedFileImportService
    {
        public bool FailC { get; set; }

        public List<string> GetAvailableSubjects(IReadOnlyList<string> fallbackSubjects) => fallbackSubjects.ToList();
        public List<string> GetAvailableTypes(IReadOnlyList<string> fallbackTypes) => fallbackTypes.ToList();
        public StudyDocument BuildDocumentFromPath(string filePath) => new();

        public DocumentImportOutcome SaveDocument(StudyDocument document)
        {
            if (FailC && document.FilePath == "C.pdf")
                return DocumentImportOutcome.Failed;
            return document.FilePath == "B.pdf"
                ? DocumentImportOutcome.SkippedDuplicate
                : DocumentImportOutcome.Imported;
        }
    }

    private sealed class RecordingDialogService : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(false);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(false);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class FakeFileDialogService : IFileDialogService
    {
        public Task<string?> ShowOpenFileAsync(string title, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null) => Task.FromResult<string?>(null);
    }

    private sealed class RecordingNavigationService : INavigationService
    {
        public List<string> Routes { get; } = [];
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) => Routes.Add(viewKey);
        public void NavigateTo(string viewKey, object? parameter) => Routes.Add(viewKey);
        public void GoBack() { }
    }

    private sealed class TestLocalizationService : ILocalizationService
    {
        public string this[string key] => key;
        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
        public void SetLanguage(SupportedLanguage language) { }
    }
}
