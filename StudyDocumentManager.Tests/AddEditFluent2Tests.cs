using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using StudyDocumentManager.Views;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Add/Edit 画面と AddDocumentDialog の Fluent 2 化（AE-01〜AE-08）の回帰証明。
/// XAML 契約（トークン利用、ラベルの一貫性、タップ領域）と、実行時の配置を固定する。
/// </summary>
public sealed class AddEditFluent2Tests
{
    [Fact]
    public void AddEdit_FieldsUseTokenHeightInsteadOfRawPixelValues()
    {
        var xaml = ReadView("AddEdit.axaml");

        Assert.Contains("Height=\"{DynamicResource HeightField}\"", xaml);
        Assert.DoesNotContain("Height=\"32\"", xaml);
        Assert.DoesNotContain("MinWidth=\"1040\"", xaml);
    }

    [Fact]
    public void AddEdit_LabelsUseTheSharedFieldLabelStyle()
    {
        var xaml = ReadView("AddEdit.axaml");

        Assert.Equal(9, CountOccurrences(xaml, "Classes=\"field-label\""));
        Assert.Equal(1, CountOccurrences(xaml, "FontWeight=\"SemiBold\""));
    }

    [Fact]
    public void AddEdit_KeepsExactlyOnePrimaryActionAndOrdersCancelBeforeSave()
    {
        var xaml = ReadView("AddEdit.axaml");

        Assert.Equal(1, CountOccurrences(xaml, "Classes=\"primary\""));
        var cancelIndex = xaml.IndexOf("x:Name=\"btnCancel\"", StringComparison.Ordinal);
        var saveIndex = xaml.IndexOf("x:Name=\"btnSave\"", StringComparison.Ordinal);
        Assert.True(cancelIndex >= 0 && saveIndex > cancelIndex, "Cancel must precede Save in the action bar");
    }

    [Fact]
    public void AddEdit_ActionBar_UsesTouchTargetToken()
    {
        var xaml = ReadView("AddEdit.axaml");
        var actionBar = xaml[xaml.IndexOf("x:Name=\"btnCancel\"", StringComparison.Ordinal)..];

        Assert.Equal(2, CountOccurrences(actionBar, "TouchTargetMinHeight"));
    }

    [Fact]
    public void AddEdit_DoesNotHardcodeHexColors()
    {
        var xaml = ReadView("AddEdit.axaml");

        Assert.DoesNotContain("#", xaml);
        Assert.DoesNotContain("Foreground=\"White\"", xaml);
    }

    [AvaloniaFact]
    public void AddEdit_SpreadsheetLayout_KeepsTwoColumnGridOnWideScreen()
    {
        var view = new AddEdit { DataContext = CreateModel() };
        var window = new Window { Width = 1280, Height = 800, Content = view };

        try
        {
            window.Show();
            Flush();

            var formGrid = view.FindControl<Grid>("formGrid")!;
            Assert.Equal(2, formGrid.ColumnDefinitions.Count);
            Assert.Equal(4, formGrid.RowDefinitions.Count);

            // 右列の 3 ブロックが 1 列目に置かれ、狭い画面でも縦積みに切り替わらない
            Assert.Equal(1, Grid.GetColumn(view.FindControl<Grid>("categoryTypeFields")!));
            Assert.Equal(1, Grid.GetColumn(view.FindControl<Grid>("authorTagsFields")!));
            Assert.Equal(1, Grid.GetColumn(view.FindControl<Grid>("deadlineImportantFields")!));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AddEdit_HeaderAndCard_ShareTheSameLeftEdge()
    {
        var view = new AddEdit { DataContext = CreateModel() };
        var window = new Window { Width = 1280, Height = 800, Content = view };

        try
        {
            window.Show();
            Flush();

            var icon = view.FindControl<Image>("addHeaderIcon")!;
            var card = view.GetVisualDescendants().OfType<Border>()
                .Single(border => border.Child is Grid grid && grid.Name == "formGrid");

            var iconX = icon.TranslatePoint(new Point(0, 0), view)!.Value.X;
            var cardX = card.TranslatePoint(new Point(0, 0), view)!.Value.X;

            // 以前は Center 指定で内容幅まで縮み、保存バーだけ右にずれていた
            Assert.InRange(Math.Abs(iconX - cardX), 0, 2);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AddEdit_StatusComboStretchesToTheColumnWidth()
    {
        var view = new AddEdit { DataContext = CreateModel() };
        var window = new Window { Width = 1280, Height = 800, Content = view };

        try
        {
            window.Show();
            Flush();

            var statusCombo = view.FindControl<ComboBox>("cmbStatus")!;
            var authorTags = view.FindControl<Grid>("authorTagsFields")!;

            // ステータスは右列の全幅を使い、以前の半分幅の ComboBox ではない
            Assert.True(statusCombo.Bounds.Width > 0);
            Assert.InRange(Math.Abs(statusCombo.Bounds.Width - authorTags.Bounds.Width), 0, 2);
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void AddDocumentDialog_UsesCardSurfaceForPathInsteadOfAccentTint()
    {
        var xaml = ReadView("AddDocumentDialog.axaml");

        Assert.DoesNotContain("info-banner", xaml);
        Assert.DoesNotContain("StatBlueBg", xaml);
        Assert.Contains("Height=\"{DynamicResource HeightField}\"", xaml);
        Assert.Equal(2, CountOccurrences(xaml, "TouchTargetMinHeight"));
    }

    [AvaloniaFact]
    public void AddEdit_DatePickerWatermark_UsesTheActiveLanguage()
    {
        var localization = new LocalizationService();
        var view = new AddEdit { DataContext = CreateModel(localization) };
        var window = new Window { Width = 1280, Height = 800, Content = view };

        try
        {
            window.Show();
            Flush();

            Assert.Equal(localization["AddEdit_DatePickerYearPlaceholder"],
                view.Resources["StringDatePickerYearText"]);

            localization.SetLanguage(SupportedLanguage.English);
            Flush();

            // Fluent の英語透かし（year / month / day）が表示されないこと
            Assert.Equal("Year", view.Resources["StringDatePickerYearText"]);
            Assert.Equal("Month", view.Resources["StringDatePickerMonthText"]);
            Assert.Equal("Day", view.Resources["StringDatePickerDayText"]);
            Assert.Equal(new[] { "Year", "Month", "Day" }, RenderedDatePickerText(view));
        }
        finally
        {
            localization.SetLanguage(SupportedLanguage.Japanese);
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AddDocumentDialog_DatePickerWatermark_UsesTheActiveLanguage()
    {
        var localization = new LocalizationService();
        if (Application.Current is not null)
            Application.Current.Resources["Loc"] = localization;

        var dialog = new AddDocumentDialog("C:/drop/test.pdf", ["Study"], ["PDF"]);

        try
        {
            dialog.Show();
            Flush();

            Assert.Equal(new[] { "年", "月", "日" }, RenderedDatePickerText(dialog));

            localization.SetLanguage(SupportedLanguage.Vietnamese);
            Flush();

            Assert.Equal(new[] { "Năm", "Tháng", "Ngày" }, RenderedDatePickerText(dialog));
        }
        finally
        {
            localization.SetLanguage(SupportedLanguage.Japanese);
            dialog.Close();
        }
    }

    private static string[] RenderedDatePickerText(Control root)
        => new[] { "PART_YearTextBlock", "PART_MonthTextBlock", "PART_DayTextBlock" }
            .Select(name => root.GetVisualDescendants().OfType<TextBlock>()
                .Single(text => text.Name == name).Text ?? string.Empty)
            .ToArray();

    [Fact]
    public void AddEdit_NotesHeightsUseTokensInsteadOfLiterals()
    {
        var addEdit = ReadView("AddEdit.axaml");
        var dialog = ReadView("AddDocumentDialog.axaml");
        var tokens = File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "ColorTokens.axaml"));

        Assert.DoesNotContain("MinHeight=\"112\"", addEdit);
        Assert.Contains("MinHeight=\"{DynamicResource MinHeightNotes}\"", addEdit);
        Assert.DoesNotContain("Height=\"60\"", dialog);
        Assert.Contains("Height=\"{DynamicResource HeightNotesSm}\"", dialog);
        Assert.Contains("x:Key=\"MinHeightNotes\"", tokens);
        Assert.Contains("x:Key=\"HeightNotesSm\"", tokens);
    }

    [Theory]
    [InlineData("Strings.resx", "AddEdit_LblName", "文書名")]
    [InlineData("Strings.resx", "AddEdit_LblFilePath", "ファイルパス")]
    [InlineData("Strings.en.resx", "AddEdit_LblName", "Document Name")]
    [InlineData("Strings.en.resx", "AddEdit_LblDeadline", "Deadline")]
    [InlineData("Strings.vi.resx", "AddEdit_LblNotes", "Ghi chú")]
    [InlineData("Strings.zh.resx", "AddEdit_LblTags", "标签")]
    public void FormLabels_DoNotCarryATrailingColon(string fileName, string key, string expected)
    {
        var document = System.Xml.Linq.XDocument.Load(
            Path.Combine(RepoRoot(), "StudyDocumentManager", "Resources", fileName));
        var value = document.Descendants("data")
            .Single(element => (string?)element.Attribute("name") == key)
            .Element("value")!.Value;

        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("Strings.resx", "AddEdit_DatePickerYearPlaceholder", "年")]
    [InlineData("Strings.en.resx", "AddEdit_DatePickerDayPlaceholder", "Day")]
    [InlineData("Strings.vi.resx", "AddEdit_DatePickerMonthPlaceholder", "Tháng")]
    [InlineData("Strings.zh.resx", "AddEdit_DatePickerYearPlaceholder", "年")]
    public void DatePickerPlaceholders_ExistInEveryLocale(string fileName, string key, string expected)
    {
        var document = System.Xml.Linq.XDocument.Load(
            Path.Combine(RepoRoot(), "StudyDocumentManager", "Resources", fileName));
        var value = document.Descendants("data")
            .Single(element => (string?)element.Attribute("name") == key)
            .Element("value")!.Value;

        Assert.Equal(expected, value);
    }

    [Fact]
    public void Theme_ProvidesKeyboardFocusRingAndDisabledSurfaceForButtons()
    {
        var theme = File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "AppTheme.axaml"));
        var tokens = File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "ColorTokens.axaml"));

        Assert.Contains("x:Key=\"FocusRingBrush\"", tokens);
        Assert.Contains("Selector=\"Button.primary:focus-visible /template/ ContentPresenter\"", theme);
        Assert.Contains("Selector=\"Button.secondary:focus-visible /template/ ContentPresenter\"", theme);
        Assert.Contains("Selector=\"Button.primary:disabled /template/ ContentPresenter\"", theme);
    }

    [Fact]
    public void HeaderIcon_UsesNeutralOutlineWhileBrandAddIconStaysForToolbars()
    {
        var addEdit = ReadView("AddEdit.axaml");
        var dialog = ReadView("AddDocumentDialog.axaml");
        var theme = File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Themes", "AppTheme.axaml"));

        Assert.Contains("x:Key=\"IconAddOutline\"", theme);
        Assert.Contains("Source=\"{DynamicResource IconAddOutline}\"", addEdit);
        Assert.Contains("Source=\"{DynamicResource IconAddOutline}\"", dialog);
        // メニュー/ツールバー用のブランド アイコンは残す
        Assert.Contains("x:Key=\"IconAdd\"", theme);
    }

    [Fact]
    public void AddDocumentDialog_SubjectAndTypeLabelsMatchTheAddEditWording()
    {
        var xaml = ReadView("AddDocumentDialog.axaml");

        // ダイアログは「科目/種類」、画面は「カテゴリ（科目）/文書種類」で用語が揺れていた
        Assert.Contains("Text=\"{loc:Localize AddEdit_LblCategory}\" Classes=\"field-label\"", xaml);
        Assert.Contains("Text=\"{loc:Localize AddEdit_LblDocType}\" Classes=\"field-label\"", xaml);
        Assert.DoesNotContain("AddEdit_LblSubject", xaml);
        Assert.DoesNotContain("AddEdit_LblType", xaml);
    }

    [AvaloniaFact]
    public void AddDocumentDialog_SaveStaysInsideTheViewportAndRemainsDefault()
    {
        var dialog = new AddDocumentDialog(
            @"C:\Users\ADMIN\Documents\Study\Computer Science\Lecture12-Advanced-Graph-Algorithms-Notes.pdf",
            ["Computer Science"],
            ["PDF"]);
        dialog.Show();

        try
        {
            Flush();
            var save = dialog.FindControl<Button>("btnSave")!;
            var cancel = dialog.FindControl<Button>("btnCancel")!;

            Assert.True(save.IsDefault);
            Assert.True(cancel.IsCancel);
            Assert.True(save.Bounds.Height >= 44, $"save button height {save.Bounds.Height}");
            Assert.True(cancel.Bounds.Height >= 44, $"cancel button height {cancel.Bounds.Height}");
            Assert.True(save.TranslatePoint(new Point(0, 0), dialog)!.Value.X >= 0);
            Assert.True(save.Bounds.Right <= dialog.Bounds.Width + 1);
        }
        finally
        {
            dialog.Close();
        }
    }

    private static AddEditModel CreateModel(LocalizationService? localization = null)
    {
        // Loc リソースは Application.Resources に登録されていないと LocalizeExtension が空文字になる
        localization ??= new LocalizationService();
        if (Application.Current is not null)
            Application.Current.Resources["Loc"] = localization;

        return new AddEditModel(
            new NullDocumentRepository(),
            new CategoryRepositoryStub(),
            new RecordingDialogService(),
            new StubFileDialogService(),
            new StubNavigationService(),
            localization);
    }

    private static string ReadView(string fileName)
        => File.ReadAllText(Path.Combine(RepoRoot(), "StudyDocumentManager", "Views", fileName));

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

    private static void Flush()
    {
        Dispatcher.UIThread.RunJobs();
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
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

    private sealed class NullDocumentRepository : StudyDocumentManager.Core.Interfaces.IDocumentRepository
    {
        public List<StudyDocument> GetAll() => [];
        public StudyDocument? GetById(int id) => null;
        public List<StudyDocument> Search(string keyword) => [];
        public List<StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocument> SearchAdvanced(
            string keyword, string subject, string type,
            DateTime? fromDate, DateTime? toDate,
            double? minSize, double? maxSize, bool? isImportant) => [];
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
}
