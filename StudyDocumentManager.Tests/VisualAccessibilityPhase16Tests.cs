using System.Text.RegularExpressions;
using System.Xml.Linq;
using StudyDocumentManager.Models;
using Xunit;

namespace StudyDocumentManager.Tests;

public sealed class VisualAccessibilityPhase16Tests
{
    private static readonly string[] ScopeViews =
    [
        "AddToCollectionDialog.axaml",
        "BatchImport.axaml",
        "BulkDelete.axaml",
        "ChangeCategoryDialog.axaml",
        "OfficeWorkspace.axaml",
        "RecycleBin.axaml",
        "TreeMap.axaml",
        "WatchedFolder.axaml"
    ];

    private static readonly string[] TouchTargetAutomationIds =
    [
        "RecycleBin_Restore",
        "RecycleBin_PermanentDelete",
        "RecycleBin_EmptyTrash",
        "BulkEdit_Apply",
        "BulkDelete_DeleteSelected",
        "AddToCollection_Confirm",
        "AddToCollection_Cancel",
        "ChangeCategory_Save",
        "ChangeCategory_Cancel",
        "BatchImport_Import",
        "BatchImport_Cancel",
        "WatchedFolder_Start",
        "WatchedFolder_Stop",
        "WatchedFolder_Add",
        "OfficeWorkspace_Save",
        "OfficeWorkspace_OpenFile"
    ];

    [Fact]
    public void ProductCode_ReadsStyleIncludedResourcesThroughTryFindResource()
    {
        // テーマトークンは Application.Styles 経由で読み込む ColorTokens.axaml にあるため、
        // Application.Resources の単純な参照では見つからない。"Loc" だけが Application.Resources に登録されている。
        var lookup = new Regex(@"\.Resources\.TryGetResource\(\s*""([^""]+)""");
        var offenders = new List<string>();
        var productDirectory = Path.Combine(GetSolutionRoot(), "StudyDocumentManager");

        foreach (var path in Directory.EnumerateFiles(productDirectory, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(productDirectory, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                continue;

            var text = File.ReadAllText(path);
            foreach (Match match in lookup.Matches(text))
            {
                if (match.Groups[1].Value == "Loc")
                    continue;
                var line = text[..match.Index].Count(c => c == '\n') + 1;
                offenders.Add($"{relative}:{line} reads \"{match.Groups[1].Value}\" via Resources.TryGetResource");
            }
        }

        Assert.True(
            offenders.Count == 0,
            "Style-included resources must be read with TryFindResource:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void ThemeTokens_MeetWcagAa_ForForegroundBackgroundPairsUsedInScope()
    {
        var tokens = LoadColorTokens();
        var pairs = new (string Foreground, string Background)[]
        {
            ("TextPrimary", "ContentBackground"),
            ("TextPrimary", "CardBackground"),
            ("TextPrimary", "SidebarBackground"),
            ("TextSecondary", "ContentBackground"),
            ("TextSecondary", "CardBackground"),
            ("TextSecondary", "SidebarBackground"),
            ("TextMuted", "ContentBackground"),
            ("TextMuted", "CardBackground"),
            ("TextMuted", "SidebarBackground"),
            ("OnColorPrimaryBrush", "AccentBrush"),
            ("OnColorPrimaryBrush", "DangerColor"),
            ("OnColorPrimaryBrush", "SuccessColor"),
            ("OnColorPrimaryBrush", "WarningColor"),
            ("OnColorPrimaryBrush", "ChipSelectedBgBrush"),
            ("ToastSuccessForegroundBrush", "ToastSuccessBrush"),
            ("ToastErrorForegroundBrush", "ToastErrorBrush"),
            ("ToastWarningForegroundBrush", "ToastWarningBrush"),
            ("ToastInfoForegroundBrush", "ToastInfoBrush")
        };

        var failures = new List<string>();
        foreach (var (foreground, background) in pairs)
        {
            Assert.True(tokens.ContainsKey(foreground), $"Missing token {foreground}");
            Assert.True(tokens.ContainsKey(background), $"Missing token {background}");
            var ratio = ContrastRatio(tokens[foreground], tokens[background]);
            if (ratio < 4.5)
                failures.Add($"{foreground} on {background} = {ratio:F2}:1");
        }

        Assert.True(failures.Count == 0, "WCAG AA text contrast failures:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void TreeMapBlockTokens_ExistAndKeepWhiteTextAtAccessibleContrast()
    {
        var tokens = LoadColorTokens();
        var failures = new List<string>();

        for (var i = 1; i <= 15; i++)
        {
            var key = $"TreeMapBlock{i}";
            if (!tokens.TryGetValue(key, out var color))
            {
                failures.Add($"{key} is missing from ColorTokens.axaml");
                continue;
            }

            var ratio = ContrastRatio(color, tokens["OnColorPrimaryBrush"]);
            if (ratio < 4.5)
                failures.Add($"{key} ({color}) on white = {ratio:F2}:1");
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void TreeMapBlocks_EncodeShareInSize()
    {
        var reports = new ReportStub();
        reports.Subjects = [("Big", 90), ("Small", 10)];
        var model = new TreeMapModel(new NavigationStub(), new DocumentRepositoryStub(), reports);

        Assert.True(model.Items[0].BlockWidth > model.Items[1].BlockWidth);
        Assert.True(model.Items[0].BlockHeight > model.Items[1].BlockHeight);
    }

    [Fact]
    public void TreeMapModel_DoesNotHardcodeColorLiterals()
    {
        var source = File.ReadAllText(FindProductFile("Models", "TreeMapModel.cs"));

        var literal = Regex.Match(source, @"#[0-9A-Fa-f]{3,8}\b");
        Assert.False(literal.Success, $"TreeMapModel.cs still contains a color literal: {literal.Value}");
        Assert.Contains("TreeMapBlock", source);
    }

    [Fact]
    public void ScopeViews_DoNotHardcodeHexOrOpaqueNamedColors()
    {
        var hexOrNamed = new Regex(@"(?:Background|Foreground|BorderBrush|Fill|Stroke)\s*=\s*""(#[0-9A-Fa-f]{3,8}|White|Black)""");
        var offenders = new List<string>();

        foreach (var view in ScopeViews)
        {
            var text = File.ReadAllText(FindProductFile("Views", view));
            foreach (Match match in hexOrNamed.Matches(text))
            {
                var line = text[..match.Index].Count(c => c == '\n') + 1;
                offenders.Add($"{view}:{line} {match.Value}");
            }
        }

        Assert.True(offenders.Count == 0, "Hardcoded colors in views:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void ScopeActionButtons_UseTheTouchTargetToken()
    {
        var offenders = new List<string>();
        var missing = new List<string>(TouchTargetAutomationIds);
        var viewTexts = ScopeViews.ToDictionary(
            view => view,
            view => File.ReadAllText(FindProductFile("Views", view)),
            StringComparer.Ordinal);

        foreach (var (view, text) in viewTexts)
        {
            foreach (var id in TouchTargetAutomationIds)
            {
                var idIndex = text.IndexOf($"AutomationId=\"{id}\"", StringComparison.Ordinal);
                if (idIndex < 0)
                    continue;

                missing.Remove(id);
                var elementStart = text.LastIndexOf('<', idIndex);
                var elementEnd = text.IndexOf('>', idIndex);
                var tag = text[elementStart..elementEnd];
                if (!tag.Contains("TouchTargetMinHeight", StringComparison.Ordinal))
                    offenders.Add($"{view}: {id}");
            }
        }

        Assert.True(missing.Count == 0,
            "Touch-target automation IDs missing from every scoped view (renamed or deleted button):\n"
            + string.Join("\n", missing));
        Assert.True(offenders.Count == 0, "Action buttons below the 44px touch target:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void OfficeWorkspace_ConfidentialityCombo_ShowsLabelsNotRawKeys()
    {
        var view = File.ReadAllText(FindProductFile("Views", "OfficeWorkspace.axaml"));

        Assert.Contains("ItemsSource=\"{Binding ConfidentialityLevelOptions}\"", view);
        Assert.Contains("SelectedValueBinding=\"{Binding Key}\"", view);
        Assert.DoesNotContain("ItemsSource=\"{Binding ConfidentialityLevels}\"", view);
    }

    [Fact]
    public void MainWindow_UndoToolbarButton_UsesUndoIcon()
    {
        var text = File.ReadAllText(FindProductFile("Views", "MainWindow.axaml"));
        var undoIndex = text.IndexOf("AutomationId=\"Toolbar_Undo\"", StringComparison.Ordinal);
        Assert.True(undoIndex >= 0);

        var buttonStart = text.LastIndexOf("<Button", undoIndex, StringComparison.Ordinal);
        var buttonEnd = text.IndexOf("</Button>", undoIndex, StringComparison.Ordinal);
        var button = text[buttonStart..buttonEnd];

        Assert.Contains("IconRestore", button);
    }

    private static Dictionary<string, string> LoadColorTokens()
    {
        var document = XDocument.Load(FindProductFile("Themes", "ColorTokens.axaml"));
        var colors = new Dictionary<string, string>(StringComparer.Ordinal);
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var element in document.Descendants())
        {
            if (element.Name.LocalName != "Color")
                continue;
            var key = element.Attribute(XName.Get("Key", XamlNamespace))?.Value;
            if (key != null)
                colors[key] = element.Value.Trim();
        }

        foreach (var element in document.Descendants())
        {
            if (element.Name.LocalName != "SolidColorBrush")
                continue;
            var key = element.Attribute(XName.Get("Key", XamlNamespace))?.Value;
            var color = element.Attribute("Color")?.Value;
            if (key == null || color == null)
                continue;

            var resolved = color.StartsWith("#", StringComparison.Ordinal)
                ? color
                : Regex.Match(color, @"StaticResource\s+([A-Za-z0-9_]+)") is { Success: true } match
                    && colors.TryGetValue(match.Groups[1].Value, out var mapped)
                    ? mapped
                    : null;

            if (resolved != null)
                tokens[key] = resolved;
        }

        foreach (var (key, value) in colors)
            tokens.TryAdd(key, value);

        return tokens;
    }

    private static double ContrastRatio(string foreground, string background)
    {
        var foregroundLuminance = RelativeLuminance(ParseColor(foreground));
        var backgroundLuminance = RelativeLuminance(ParseColor(background));
        var lighter = Math.Max(foregroundLuminance, backgroundLuminance);
        var darker = Math.Min(foregroundLuminance, backgroundLuminance);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static (byte R, byte G, byte B) ParseColor(string value)
    {
        var hex = value.TrimStart('#');
        if (hex.Length == 8)
            hex = hex[2..];
        return (Convert.ToByte(hex[..2], 16), Convert.ToByte(hex[2..4], 16), Convert.ToByte(hex[4..6], 16));
    }

    private static double RelativeLuminance((byte R, byte G, byte B) color)
    {
        static double Normalize(byte channel)
        {
            var value = channel / 255d;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Normalize(color.R)) + (0.7152 * Normalize(color.G)) + (0.0722 * Normalize(color.B));
    }

    private const string XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private sealed class ReportStub : StudyDocumentManager.Core.Interfaces.IReportRepository
    {
        public List<(string Label, int Count)> Subjects { get; set; } = [];
        public List<(string Label, int Count)> Types { get; set; } = [];
        public List<(string Label, int Count)> GetBySubject() => Subjects;
        public List<(string Label, int Count)> GetByType() => Types;
        public List<(string Label, int Count)> GetByDay(int days = 7) => [];
        public List<(string Label, int Count)> GetByMonth(int months = 12) => [];
    }

    private sealed class DocumentRepositoryStub : StudyDocumentManager.Core.Interfaces.IDocumentRepository
    {
        public List<StudyDocumentManager.Core.Entities.StudyDocument> GetAll() => [];
        public StudyDocumentManager.Core.Entities.StudyDocument? GetById(int id) => null;
        public List<StudyDocumentManager.Core.Entities.StudyDocument> Search(string keyword) => [];
        public List<StudyDocumentManager.Core.Entities.StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocumentManager.Core.Entities.StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [];
        public bool Add(StudyDocumentManager.Core.Entities.StudyDocument document) => false;
        public bool AddWithCatalogs(StudyDocumentManager.Core.Entities.StudyDocument document) => false;
        public bool Update(StudyDocumentManager.Core.Entities.StudyDocument document) => false;
        public bool Delete(int id) => false;
        public List<string> GetDistinctSubjects() => [];
        public List<string> GetDistinctTypes() => [];
        public List<string> GetDistinctTags() => [];
        public List<StudyDocumentManager.Core.Entities.StudyDocument> GetUpcomingDeadlines(int days) => [];
        public List<StudyDocumentManager.Core.Entities.StudyDocument> GetOverdueDocuments() => [];
        public void EnsureSubjectExists(string subject) { }
        public void EnsureTypeExists(string type) { }
    }

    private sealed class NavigationStub : StudyDocumentManager.Core.Interfaces.INavigationService
    {
        public bool CanGoBack => false;
        public void NavigateTo(string viewKey) { }
        public void NavigateTo(string viewKey, object? parameter) { }
        public void GoBack() { }
    }

    private static string FindProductFile(params string[] pathSegments)
        => Path.Combine([GetSolutionRoot(), "StudyDocumentManager", .. pathSegments]);

    private static string GetSolutionRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("Could not locate the solution root.");
    }
}
