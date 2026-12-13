using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.DTOs;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using StudyDocumentManager.Views;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Phase 12（G3 Dashboard のデータグリッドと状態）の回帰証明。期限セルの描画、
/// 並べ替え可能な列、著者検索の整合、挨拶の意味、死んだプロパティの削除、
/// 有効フィルタバッジ、シェルレベルでの期限列描画を対象とする。
/// </summary>
public sealed class DashboardPhase12Tests : DatabaseTestBase
{
    private static LocalizationService GetLocalization()
    {
        var localization = new LocalizationService();
        Application.Current!.Resources["Loc"] = localization;
        return localization;
    }

    private StudyDocument Seed(string name, DateTime? deadline = null, bool important = false, string author = "")
    {
        Assert.True(Repo.Add(new StudyDocument
        {
            Name = name,
            Subject = "Math",
            Type = "PDF",
            FilePath = $@"C:\phase12\{Guid.NewGuid():N}.pdf",
            Deadline = deadline,
            IsImportant = important,
            Author = author
        }));
        return Repo.GetAll().Single(d => d.Name == name);
    }

    private DashboardModel CreateModel(ILocalizationService localization)
        => new(
            new DocumentRepository(Db),
            new DocumentRepository(Db),
            new CategoryRepository(Db),
            new CollectionRepository(Db),
            new RecentFileRepository(Db),
            new RecordingDialogService(),
            new StubFileDialogService(),
            new Phase12CustomDialog(),
            new StubNavigationService(),
            new StubClipboardService(),
            new StubProcessLauncherService(),
            new Phase12ExportService(),
            new Phase12BackupService(),
            localization);

    private static (StudyDocumentManager.Views.Dashboard View, Window Window) Mount(DashboardModel model)
    {
        var view = new StudyDocumentManager.Views.Dashboard { DataContext = model };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        window.Show();
        Flush();
        return (view, window);
    }

    private static bool WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            Flush();
            if (condition())
                return true;
            Thread.Sleep(15);
        }

        Flush();
        return condition();
    }

    private static void Flush()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    [AvaloniaFact]
    public void DeadlineCell_OverdueDeadline_PaintsTextWithResolvedForeground()
    {
        Seed("Overdue doc", DateTime.Today.AddDays(-10));
        var model = CreateModel(GetLocalization());
        var (view, window) = Mount(model);

        try
        {
            var grid = view.FindControl<DataGrid>("dgvDocuments")!;
            Assert.True(WaitUntil(() => grid.ItemsSource != null), "DataGrid ItemsSource was never populated");

            var deadlineText = view.GetVisualDescendants().OfType<TextBlock>()
                .FirstOrDefault(t => t.Text == DateTime.Today.AddDays(-10).ToString("dd/MM/yyyy"));
            Assert.NotNull(deadlineText);

            // 根本原因の証明: converter は null ではなく実際のブラシを解決しなければならない。
            var expected = Application.Current!.TryFindResource("DeadlineOverdueTextBrush", out var brush);
            Assert.True(expected, "DeadlineOverdueTextBrush must be reachable via TryFindResource");
            Assert.Same(brush, deadlineText!.Foreground);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DeadlineCell_FutureDeadline_RendersTextForDocumentsWithDeadlineOnly()
    {
        Seed("With deadline", DateTime.Today.AddDays(10));
        Seed("Without deadline");
        var model = CreateModel(GetLocalization());
        var (view, window) = Mount(model);

        try
        {
            var grid = view.FindControl<DataGrid>("dgvDocuments")!;
            Assert.True(WaitUntil(() => grid.ItemsSource != null), "DataGrid ItemsSource was never populated");

            var expected = DateTime.Today.AddDays(10).ToString("dd/MM/yyyy", CultureInfo.CurrentCulture);
            Assert.True(
                WaitUntil(() => view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == expected)),
                "Deadline text was not rendered for a document with a deadline");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DeadlineCell_RendersInsideMainWindowContentTemplate()
    {
        Seed("Deadline in shell", DateTime.Today.AddDays(-10));
        var localization = GetLocalization();
        var model = CreateModel(localization);
        var content = new ContentControl
        {
            Content = model,
            ContentTemplate = new FuncDataTemplate<DashboardModel>((_, _) => new StudyDocumentManager.Views.Dashboard())
        };
        var window = new Window { Content = content, Width = 1280, Height = 800 };
        window.Show();
        Flush();

        try
        {
            Assert.True(WaitUntil(() => model.Documents.Count > 0), "dashboard never loaded");
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToHashSet();
            Assert.Contains(DateTime.Today.AddDays(-10).ToString("dd/MM/yyyy"), texts);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void DataGrid_SortableColumnsDeclareSortMemberPath()
    {
        GetLocalization();
        var view = new StudyDocumentManager.Views.Dashboard();
        var grid = view.FindControl<DataGrid>("dgvDocuments")!;

        Assert.Equal("Type", grid.Columns[2].SortMemberPath);
        Assert.Equal("CreatedAt", grid.Columns[3].SortMemberPath);
        Assert.Equal("FileSize", grid.Columns[4].SortMemberPath);
        Assert.Equal("Deadline", grid.Columns[6].SortMemberPath);
    }

    [Fact]
    public void AdvancedSearch_KeywordMatchesAuthor_OnEveryDashboardSearchPath()
    {
        Seed("Meeting minutes", author: "Ada Lovelace");

        Assert.Single(Repo.SearchAdvancedWithNotes("Lovelace", null, null, null, null, null, null, null));
        Assert.Single(Repo.SearchAdvancedWithStatus("Lovelace", null, null, null, null, null, null, null, null));
        Assert.Single(Repo.SearchAdvanced("Lovelace", "", "", null, null, null, null, null));
    }

    [Fact]
    public void ConsolidatedSearchBuilder_KeepsParityAcrossEntryPoints()
    {
        Seed("Alpha document", author: "Ada");
        Seed("Beta document");
        Seed("Gamma document", important: true);

        static string[] Names(List<StudyDocument> docs) => [.. docs.Select(d => d.Name).Order(StringComparer.Ordinal)];

        foreach (var keyword in new[] { "", "Alpha", "Beta" })
        {
            var plain = Names(Repo.SearchAdvanced(keyword, "", "", null, null, null, null, null));
            Assert.Equal(plain, Names(Repo.SearchAdvancedWithNotes(keyword, null, null, null, null, null, null, null)));
            Assert.Equal(plain, Names(Repo.SearchAdvancedWithStatus(keyword, null, null, null, null, null, null, null, null)));
        }

        Assert.Equal(["Gamma document"], Names(Repo.SearchAdvanced("", "", "", null, null, null, null, true)));
    }

    [Fact]
    public void GreetingSubtitle_ReportsUpcomingDeadlines_NotOverdueCount()
    {
        Seed("Overdue", DateTime.Today.AddDays(-10));
        Seed("Soon", DateTime.Today.AddDays(1));
        Seed("Later", DateTime.Today.AddDays(5));
        Seed("Important no deadline", important: true);

        var model = CreateModel(new Phase12Localization());
        model.Initialize();

        // 重要な文書 1 件、7 日以内の期限 2 件。期限超過のものは数えない。
        Assert.Equal("1|2", model.GreetingSubtitle);
    }

    [Theory]
    [InlineData("PreviewIcon")]
    [InlineData("LastBackupDisplay")]
    [InlineData("IsBackupStale")]
    [InlineData("LastBackupWarning")]
    [InlineData("BackupDirectoryInfo")]
    [InlineData("RecentQuickAccessDocuments")]
    [InlineData("QuickEditGhiChuCommand")]
    public void DashboardModel_DoesNotExposeDeadMembers(string memberName)
    {
        var type = typeof(DashboardModel);
        Assert.Null(type.GetProperty(memberName));
        Assert.Null(type.GetMethod($"{memberName.Replace("Command", string.Empty)}Async",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic));
    }

    [AvaloniaFact]
    public void ActiveFilterCount_IsRenderedWhenFilterApplied()
    {
        Seed("Filtered doc");
        var model = CreateModel(GetLocalization());
        var (view, window) = Mount(model);

        try
        {
            var grid = view.FindControl<DataGrid>("dgvDocuments")!;
            Assert.True(WaitUntil(() => grid.ItemsSource != null), "DataGrid ItemsSource was never populated");

            model.SelectedStatus = DocumentStatus.Read;

            Assert.True(WaitUntil(() => view.GetVisualDescendants()
                .OfType<TextBlock>()
                .Any(text => AutomationProperties.GetAutomationId(text) == "Dashboard_ActiveFilterCount")),
                "Active filter count badge was not rendered");

            var badgeText = view.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(text => AutomationProperties.GetAutomationId(text) == "Dashboard_ActiveFilterCount");
            Assert.Equal("1", badgeText.Text);
            Assert.True(badgeText.IsVisible);
            Assert.True(model.HasActiveFilters);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void Refresh_KeepsFilters_AndNotifiesBadgeUnchanged()
    {
        Seed("Filtered doc");
        var model = CreateModel(new Phase12Localization());
        model.Initialize();
        model.SelectedStatus = DocumentStatus.Read;
        Assert.True(model.HasActiveFilters);
        Assert.Equal(1, model.ActiveFilterCount);

        var changed = new List<string?>();
        model.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        model.RefreshCommand.Execute(null);

        // Refresh はフィルタを保持する（仕様変更: 旧仕様はリセットしていた）
        Assert.True(model.HasActiveFilters);
        Assert.Equal(1, model.ActiveFilterCount);
        Assert.Equal(DocumentStatus.Read, model.SelectedStatus);
        Assert.Contains(nameof(DashboardModel.HasActiveFilters), changed);
        Assert.Contains(nameof(DashboardModel.ActiveFilterCount), changed);
    }

    private sealed class Phase12Localization : ILocalizationService
    {
        public string this[string key] => key switch
        {
            "Dashboard_GreetingMorning" or "Dashboard_GreetingAfternoon" or "Dashboard_GreetingEvening" => "Greeting",
            "Dashboard_GreetingSummary" => "{0}|{1}",
            _ => key
        };

        public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;
        public void SetLanguage(SupportedLanguage language) { }
        public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = [];
        public event EventHandler? LanguageChanged { add { } remove { } }
    }

    private sealed class Phase12CustomDialog : ICustomDialogService
    {
        public Task<string?> ShowOpenFileAsync(string title, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory) => Task.FromResult<string?>(null);
        public Task<AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types) => Task.FromResult<AddDocumentDraft?>(null);
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(string collectionName, IEnumerable<StudyDocument> allDocuments, IEnumerable<int> alreadyInCollection) => Task.FromResult<List<StudyDocument>?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(string documentName, IList<(int Id, string Name, int DocCount)> collections) => Task.FromResult((-1, (string?)null));
    }

    private sealed class Phase12ExportService : IExportService
    {
        public Task<ExportResult> ExportCsvAsync(IReadOnlyList<StudyDocument> documents, string? suggestedFileName)
            => Task.FromResult(new ExportResult(true));
    }

    private sealed class Phase12BackupService : IBackupService
    {
        public Task<(bool Success, string? Path, string? Error)> BackupAsync() => Task.FromResult<(bool, string?, string?)>((true, null, null));
        public Task<(bool Success, string? Error)> RestoreAsync() => Task.FromResult<(bool, string?)>((true, null));
    }
}
