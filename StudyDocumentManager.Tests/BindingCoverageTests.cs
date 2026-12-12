using System.Globalization;
using System.Text.RegularExpressions;
using StudyDocumentManager.Services;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// G9 Phase 18 の回帰ガード。対象ビューモデルの公開バインド可能プロパティ／コマンドは、
/// 対応する .axaml から参照される（Binding、x:Bind、コードビハインド）か、
/// 許可リスト（内部向け・テスト専用メンバー）に載っていなければならない。
/// </summary>
public class BindingCoverageTests
{
    private static readonly (string Model, string View)[] Pairs =
    [
        ("PersonalNoteModel", "PersonalNote"),
        ("FileIntegrityCheckModel", "FileIntegrityCheck"),
        ("DuplicateDetectionModel", "DuplicateDetection"),
        ("ImportInboxModel", "ImportInbox"),
        ("BatchImportModel", "BatchImport"),
        ("WatchedFolderModel", "WatchedFolder"),
    ];

    /// <summary>
    /// XAML で意図的にバインドしない公開メンバーと、公開のままでよい理由。
    /// 抽出処理が見つけなくなった項目は理由が陳腐化しており、
    /// <see cref="Allowlist_OnlyListsExtractedMembers"/> が失敗する。
    /// </summary>
    private static readonly Dictionary<string, Dictionary<string, string>> Allowlist = new()
    {
        ["PersonalNoteModel"] = new()
        {
            ["Notes"] = "Internal backing collection; the view binds FilteredNotes, not Notes directly.",
            ["NotesCount"] = "Mirrored by the bound FilteredNotesCount chip; kept for tests.",
            ["DocumentId"] = "Set by Load(int, string); asserted in tests, not user-facing.",
            ["IsEditingExistingNote"] = "No view, code-behind, or test reference in this PR. Deleting it needs a product-file change.",
            ["SetFilterCommand"] = "Generated command has no binding or caller in this PR. Deleting it needs a product-file change.",
        },
        ["FileIntegrityCheckModel"] = new()
        {
            ["HasScanned"] = "Internal scan state folded into the bound IsInitialState/IsHealthyState.",
            ["IsCheckCancelled"] = "Internal scan state folded into the bound IsInitialState/IsHealthyState.",
            ["TotalChecked"] = "Count folded into the bound StatusText/HealthySummaryText.",
            ["MissingCount"] = "Count folded into the bound IsHealthyState/StatusText.",
        },
        ["DuplicateDetectionModel"] = new()
        {
            ["HasScanned"] = "Internal scan state folded into the bound IsInitialState/IsCleanState.",
            ["TotalGroups"] = "Count folded into the bound IsCleanState.",
        },
        ["ImportInboxModel"] = new()
        {
            ["SelectedItems"] = "Wired through code-behind selection events (AddSelected/RemoveSelected).",
            ["StateFilter"] = "Derived from the bound SelectedStateOption; consumed by Refresh only.",
            ["GoBackCommand"] = "Never bound or executed in this PR. Deleting it needs a product-file change.",
        },
        ["BatchImportModel"] = new()
        {
            ["FailedItems"] = "Test probe over Files; the grid reads FileImportItem.IsFailed directly.",
            ["SucceededCount"] = "Operation-progress probe with no binding or caller in this PR.",
            ["SkippedCount"] = "Operation-progress probe with no binding or caller in this PR.",
            ["ImportedCount"] = "Counter folded into the bound ImportStatusMessage; asserted in tests.",
            ["SkippedDuplicateCount"] = "Counter folded into the bound ImportStatusMessage; asserted in tests.",
            ["FailedCount"] = "Counter folded into the bound ImportStatusMessage/ImportErrorMessage; asserted in tests.",
            ["IsImportCancelled"] = "Flag folded into the bound ImportStatusMessage; asserted in tests.",
        },
        ["WatchedFolderModel"] = new()
        {
            ["IsStopped"] = "Service-state probe asserted in WatchedFolderModelTests; not user-facing.",
            ["GoBackCommand"] = "Never bound or executed in this PR. Deleting it needs a product-file change.",
        },
    };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "StudyDocumentManager.sln")))
            dir = dir.Parent!;
        return dir!.FullName;
    }

    private static string ReadRepoFile(params string[] parts)
        => File.ReadAllText(Path.Combine([RepoRoot(), .. parts]));

    [Fact]
    public void ScopedModels_HaveNoUnboundPublicMembers()
    {
        var dead = new List<string>();

        foreach (var (model, view) in Pairs)
        {
            var modelText = ReadRepoFile("StudyDocumentManager", "Models", $"{model}.cs");
            var viewText = ReadRepoFile("StudyDocumentManager", "Views", $"{view}.axaml");
            var codeBehind = ReadRepoFile("StudyDocumentManager", "Views", $"{view}.axaml.cs");

            var allowed = Allowlist.GetValueOrDefault(model, []);
            var referenced = viewText + codeBehind;
            var members = ExtractBindableMembers(modelText);

            // 何も抽出できずに黙って通るガードは、ガードが無いより悪い。
            Assert.True(members.Count >= 8,
                $"{model}: extractor found only {members.Count} bindable members; the scanner is broken.");

            foreach (var name in members)
            {
                if (allowed.ContainsKey(name))
                    continue;

                // XAML（Binding の Path、x:Name、DataTemplate のフィールド）か
                // コードビハインドに名前が出ていれば、バインド済みとみなす。
                var bound = Regex.IsMatch(referenced, $@"\b{Regex.Escape(name)}\b");
                if (!bound)
                    dead.Add($"{model}.{name} -> {view}.axaml");
            }
        }

        Assert.True(dead.Count == 0,
            "Dead (unbound) public members detected:\n" + string.Join("\n", dead));
    }

    [Fact]
    public void Allowlist_OnlyListsExtractedMembers()
    {
        var stale = new List<string>();

        foreach (var (model, _) in Pairs)
        {
            var members = ExtractBindableMembers(
                ReadRepoFile("StudyDocumentManager", "Models", $"{model}.cs"));
            foreach (var allowed in Allowlist.GetValueOrDefault(model, []).Keys)
            {
                if (!members.Contains(allowed))
                    stale.Add($"{model}.{allowed}");
            }
        }

        Assert.True(stale.Count == 0,
            "Allowlist entries no longer found by the extractor (stale reasons):\n" + string.Join("\n", stale));
    }

    /// <summary>
    /// 外側のモデルクラスだけから、公開プロパティ名と生成コマンド名を抽出する。
    /// 対象は式・本体付きプロパティ、[ObservableProperty] のバッキングフィールド、
    /// [RelayCommand] メソッド。入れ子の DTO 型と外側クラスより後に宣言したメンバーは、
    /// 別の DataTemplate でバインドされるため除外する。
    /// </summary>
    internal static List<string> ExtractBindableMembers(string modelText)
    {
        var names = new List<string>();

        var classMatch = Regex.Match(modelText,
            @"^public\s+(?:partial\s+)?class\s+[A-Za-z0-9_]+[^\r\n]*",
            RegexOptions.Multiline);
        if (!classMatch.Success)
            return names;

        // 外側クラスの本体は、次の桁 0 の型宣言で終わる。入れ子型はインデントされるため、
        // スキャンが途中で終わることはない。
        var bodyStart = classMatch.Index + classMatch.Length;
        var nextType = Regex.Match(modelText[bodyStart..],
            @"^(?:public|internal)\s+(?:sealed\s+|abstract\s+|static\s+|partial\s+)*(?:class|record|enum|struct|interface)\s",
            RegexOptions.Multiline);
        var topLevel = nextType.Success
            ? modelText[bodyStart..(bodyStart + nextType.Index)]
            : modelText[bodyStart..];

        // 4 スペースのインデントは外側クラスのメンバー。入れ子型のメンバーは
        // 8 スペースのままなので、このスキャンに紛れ込まない。
        foreach (Match m in Regex.Matches(topLevel,
            @"^ {4}public\s+(?!(?:sealed\s+|abstract\s+|static\s+|partial\s+)*(?:class|record|enum|struct|interface|delegate)\b)[A-Za-z_<>,\[\]?\. ]+?\s([A-Z][A-Za-z0-9_]*)\s*(=>|\{)",
            RegexOptions.Multiline))
        {
            names.Add(m.Groups[1].Value);
        }

        foreach (Match m in Regex.Matches(topLevel,
            @"^ {4}\[ObservableProperty[^\]]*\]\s*(?:\[[^\]]*\]\s*)*private\s+[A-Za-z_<>,\[\]?\. ]+?_([A-Za-z0-9_]+)\s*(?:=[^;]*)?;",
            RegexOptions.Multiline))
        {
            var raw = m.Groups[1].Value;
            names.Add(char.ToUpperInvariant(raw[0]) + raw[1..]);
        }

        // [RelayCommand] private/public ... XxxYyyAsync( -> XxxCommand（ツールキットが Async を落とす）
        foreach (Match m in Regex.Matches(topLevel,
            @"^ {4}\[RelayCommand(?:\([^\)]*\))?\]\s*(?:\[[^\]]*\]\s*)*(?:private|public)\s+(?:async\s+)?[A-Za-z_<>,\[\]?\. ]+?\s([A-Za-z0-9_]+)\s*\(",
            RegexOptions.Multiline))
        {
            var method = m.Groups[1].Value;
            if (method.EndsWith("Async", StringComparison.Ordinal))
                method = method[..^"Async".Length];
            names.Add(method + "Command");
        }

        return names.Distinct().ToList();
    }

    private const string SyntheticModel = """
        namespace Sample;

        public partial class SampleModel : ModelBase
        {
            [ObservableProperty] private int _first;

            public int Second => 2;

            public sealed class Nested
            {
                public int Hidden { get; set; }
            }

            [RelayCommand]
            private void Third() { }

            public int Fourth { get; set; }
        }

        public class TailType
        {
            public int NotPart { get; set; }
        }
        """;

    [Fact]
    public void Extractor_ReadsOnlyTheOuterClass_NotNestedOrTrailingTypes()
    {
        var members = ExtractBindableMembers(SyntheticModel);

        Assert.Contains("First", members);
        Assert.Contains("Second", members);
        Assert.Contains("ThirdCommand", members);
        Assert.Contains("Fourth", members);
        Assert.DoesNotContain("Hidden", members);
        Assert.DoesNotContain("NotPart", members);
    }

    [Fact]
    public void LocalizationIndexer_ReturnsBracketedKey_ForKeysMissingFromResources()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var localization = new LocalizationService();
            const string missingKey = "Review88_MissingKeyProbe_DoesNotExist";

            Assert.Equal($"[{missingKey}]", localization[missingKey]);
            Assert.NotEqual("[Nav_Dashboard]", localization["Nav_Dashboard"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }
}
