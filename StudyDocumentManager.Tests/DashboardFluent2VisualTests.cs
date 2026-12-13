using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using StudyDocumentManager.Converters;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Dashboard の Fluent 2 化（D-01/D-02/D-03/D-05/D-06/D-09）の回帰証明。
/// XAML 契約と、実行時のラベル折り畳み・チップ境界線・サイズ書式を固定する。
/// </summary>
public sealed class DashboardFluent2VisualTests : DatabaseTestBase
{
    [Fact]
    public void Dashboard_DoesNotPaintStatCardsWithPastelBackgrounds()
    {
        var xaml = ReadDashboard();

        Assert.DoesNotContain("StatBlueBg", xaml);
        Assert.DoesNotContain("StatGreenBg", xaml);
        Assert.DoesNotContain("StatAmberBg", xaml);
        Assert.DoesNotContain("StatRedBg", xaml);

        var statsStart = xaml.IndexOf("═══ 統計カード ═══", StringComparison.Ordinal);
        var statsEnd = xaml.IndexOf("═══ データグリッド ═══", statsStart, StringComparison.Ordinal);
        Assert.True(statsStart >= 0 && statsEnd > statsStart, "stat card section markers not found");

        var stats = xaml[statsStart..statsEnd];
        Assert.Equal(6, CountOccurrences(stats, "Background=\"{DynamicResource CardBackground}\""));
        Assert.Equal(6, CountOccurrences(stats, "Width=\"8\" Height=\"8\" CornerRadius=\"{DynamicResource RadiusFull}\""));
    }

    [Fact]
    public void DeadlineChip_UsesBorderForSeverityAndDoesNotFillTheCell()
    {
        var chip = ExtractElement(ReadDashboard(), "DataGridTemplateColumn", "Dashboard_ColDeadline", "</DataGridTemplateColumn>");

        Assert.Contains("Background=\"{DynamicResource CardBackground}\"", chip);
        Assert.Contains("BorderThickness=\"1\"", chip);
        Assert.Contains("BorderBrush=\"{Binding Deadline, Converter={x:Static conv:DeadlineBrushConverter.Instance}}\"", chip);
        Assert.DoesNotContain("Background=\"{Binding Deadline", chip);
    }

    [Fact]
    public void SubjectAndNameColumns_DeclareToolTipsAndTypeKeepsTheTextColumn()
    {
        var xaml = ReadDashboard();

        Assert.Contains("ToolTip.Tip=\"{Binding Subject}\"", xaml);
        Assert.Contains("ToolTip.Tip=\"{Binding Name}\"", xaml);
        Assert.Contains("CellTheme=\"{StaticResource DashboardTypeCellTheme}\"", xaml);
        Assert.Contains("<Setter Property=\"ToolTip.Tip\" Value=\"{Binding Type}\"/>", xaml);
    }

    [Fact]
    public void SizeColumn_FormatsWithMegabyteUnit()
    {
        // FileSizeTextConverter が null を空文字にするため単独の "MB" が残らない
        Assert.Contains(
            "Binding=\"{Binding FileSize, Mode=OneWay, Converter={x:Static conv:FileSizeTextConverter.Instance}}\"",
            ReadDashboard());
    }

    [Fact]
    public void AdvancedFilterGroups_UseSixteenPixelGap()
    {
        var tokens = File.ReadAllText(
            Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "ColorTokens.axaml"));

        Assert.Contains("<Thickness x:Key=\"MarginFilterGroup\">0,0,16,0</Thickness>", tokens);
    }

    [Fact]
    public void DeadlineChipTokens_AreGhostBordersWithReadableText()
    {
        var tokens = File.ReadAllText(
            Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "ColorTokens.axaml"));

        // 境界線だけ 35% の濃さ、文字は白地で 4.5:1 を満たす fg トークンへ戻す
        Assert.Contains("x:Key=\"DeadlineOverdueBrush\"      Color=\"#59C42B1C\"", tokens);
        Assert.Contains("x:Key=\"DeadlineUrgentBrush\"       Color=\"#599A6300\"", tokens);
        Assert.Contains("x:Key=\"DeadlineUpcomingBrush\"     Color=\"#59EAB308\"", tokens);
        Assert.Contains("x:Key=\"DeadlineOverdueTextBrush\"  Color=\"{StaticResource StatusRed}\"", tokens);
        Assert.Contains("x:Key=\"DeadlineUrgentTextBrush\"   Color=\"{StaticResource StatusAmber}\"", tokens);
        Assert.Contains("x:Key=\"DeadlineUpcomingTextBrush\" Color=\"{StaticResource TextDark}\"", tokens);
    }

    [Fact]
    public void WidthAtLeastConverter_KeepsLabelsWhenWidthIsUnknownAndHidesThemWhenNarrow()
    {
        Assert.Equal(true, WidthAtLeastConverter.Instance.Convert(1200d, typeof(bool), "1160", CultureInfo.InvariantCulture));
        Assert.Equal(false, WidthAtLeastConverter.Instance.Convert(960d, typeof(bool), "1160", CultureInfo.InvariantCulture));
        Assert.Equal(true, WidthAtLeastConverter.Instance.Convert(null, typeof(bool), "1160", CultureInfo.InvariantCulture));
        Assert.Equal(true, WidthAtLeastConverter.Instance.Convert(960d, typeof(bool), "wide", CultureInfo.InvariantCulture));
    }

    [AvaloniaFact]
    public void Dashboard_FilterLabels_CollapseAtNarrowWidthAndReturnAtWideWidth()
    {
        var localization = new LocalizationService();
        Application.Current!.Resources["Loc"] = localization;
        var model = CreateModel(localization);
        var view = new StudyDocumentManager.Views.Dashboard { DataContext = model };
        var window = new Window { Content = view, Width = 960, Height = 640 };

        try
        {
            window.Show();
            Flush();

            var labels = view.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.Text == localization["Dashboard_LblCategory"]
                            || text.Text == localization["Dashboard_LblType"]
                            || text.Text == localization["DS_Label_Status"])
                .ToList();
            Assert.Equal(3, labels.Count);
            Assert.All(labels, label => Assert.False(label.IsVisible));

            window.Width = 1280;
            Flush();

            Assert.All(labels, label => Assert.True(label.IsVisible, $"label '{label.Text}' did not return at 1280"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Dashboard_TypeCell_ExposesFullValueAsToolTip()
    {
        var localization = new LocalizationService();
        Application.Current!.Resources["Loc"] = localization;
        Assert.True(Repo.Add(new StudyDocument
        {
            Name = "Typed doc",
            Subject = "Computer Science",
            Type = "PDF",
            FilePath = @"C:\fluent2\typed.pdf"
        }));

        var model = CreateModel(localization);
        var view = new StudyDocumentManager.Views.Dashboard { DataContext = model };
        var window = new Window { Content = view, Width = 1280, Height = 800 };

        try
        {
            window.Show();
            var grid = view.FindControl<DataGrid>("dgvDocuments")!;
            Assert.True(WaitUntil(() => grid.ItemsSource != null), "DataGrid ItemsSource was never populated");

            var typeCell = view.GetVisualDescendants().OfType<DataGridCell>()
                .FirstOrDefault(cell => cell.DataContext is StudyDocument document && document.Name == "Typed doc"
                                        && cell.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "PDF"));
            Assert.NotNull(typeCell);

            var tip = ToolTip.GetTip(typeCell!);
            Assert.Equal("PDF", tip);
        }
        finally
        {
            window.Close();
        }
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
            new StubCustomDialog(),
            new StubNavigationService(),
            new StubClipboardService(),
            new StubProcessLauncherService(),
            new StubExport(),
            new StubBackup(),
            localization);

    private static void Flush()
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    private static bool WaitUntil(Func<bool> condition, int timeoutMs = 3000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            Flush();
            if (condition())
                return true;
            Thread.Sleep(15);
        }

        Flush();
        return condition();
    }

    private static string ReadDashboard()
        => File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Views", "Dashboard.axaml"));

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

    private static string ExtractElement(string xaml, string openTag, string marker, string closeTag)
    {
        var markerIndex = xaml.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(markerIndex >= 0, $"Marker {marker} not found");
        var start = xaml.LastIndexOf('<' + openTag, markerIndex, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Opening {openTag} not found");
        var end = xaml.IndexOf(closeTag, markerIndex, StringComparison.Ordinal);
        Assert.True(end >= 0, $"Closing {closeTag} not found");
        return xaml[start..(end + closeTag.Length)];
    }

    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }

    private sealed class StubCustomDialog : ICustomDialogService
    {
        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory)
            => Task.FromResult<string?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(string documentName, IList<(int Id, string Name, int DocCount)> collections)
            => Task.FromResult((-1, (string?)null));
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(string collectionName, IEnumerable<StudyDocument> allDocuments, IEnumerable<int> alreadyInCollection)
            => Task.FromResult<List<StudyDocument>?>(null);
        public Task<StudyDocumentManager.Core.DTOs.AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types)
            => Task.FromResult<StudyDocumentManager.Core.DTOs.AddDocumentDraft?>(null);
    }

    private sealed class StubExport : IExportService
    {
        public Task<ExportResult> ExportCsvAsync(IReadOnlyList<StudyDocument> documents, string? suggestedFileName)
            => Task.FromResult(new ExportResult(true));
    }

    private sealed class StubBackup : IBackupService
    {
        public Task<(bool Success, string? Path, string? Error)> BackupAsync() => Task.FromResult<(bool, string?, string?)>((true, null, null));
        public Task<(bool Success, string? Error)> RestoreAsync() => Task.FromResult<(bool, string?)>((true, null));
    }
}
