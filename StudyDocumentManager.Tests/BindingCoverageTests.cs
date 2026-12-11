using System.Text.RegularExpressions;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// G9 Phase 18 regression guard: every public bindable property/command on a
/// scoped view-model must be referenced (Binding, x:Bind, code-behind) by its
/// companion .axaml, or appear in the allowlist (internal/test-only members).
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
    /// Public members deliberately not bound in XAML: used by code-behind,
    /// tests, or other models. Keep minimal; new entries need a justification
    /// in docs/qa/fix-phase-18.md.
    /// </summary>
    private static readonly Dictionary<string, string[]> Allowlist = new()
    {
        ["PersonalNoteModel"] =
        [
            "NotesCount", // mirrored by FilteredNotesCount chip; kept for tests
        ],
        ["FileIntegrityCheckModel"] = [],
        ["DuplicateDetectionModel"] = [],
        ["ImportInboxModel"] =
        [
            // Wired through code-behind selection events (AddSelected/RemoveSelected)
            "SelectedItems", "HasSelection",
        ],
        ["BatchImportModel"] =
        [
            // Top-level enum type name caught by the property regex; not a member.
            "BatchImportFailureCode",
        ],
        ["WatchedFolderModel"] =
        [
            // Service-state probe asserted in WatchedFolderModelTests; not user-facing.
            "IsStopped",
        ],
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

            foreach (var name in ExtractBindableMembers(modelText))
            {
                if (allowed.Contains(name))
                    continue;

                // A member counts as bound when its name appears in the XAML
                // (Binding Path, x:Name, DataTemplate field) or the code-behind.
                var bound = Regex.IsMatch(referenced, $@"\b{Regex.Escape(name)}\b");
                if (!bound)
                    dead.Add($"{model}.{name} -> {view}.axaml");
            }
        }

        Assert.True(dead.Count == 0,
            "Dead (unbound) public members detected:\n" + string.Join("\n", dead));
    }

    /// <summary>
    /// Extracts public property and generated command names from a model file:
    /// expression/body properties and [RelayCommand] methods. Nested classes
    /// (item/DTO types at the file bottom) are excluded because their members
    /// bind through DataTemplates of other types.
    /// </summary>
    private static List<string> ExtractBindableMembers(string modelText)
    {
        var names = new List<string>();

        // Trim the file at the first nested type declaration (indented class).
        var topLevel = modelText;
        var nestedMatch = Regex.Match(modelText, @"^\s+(?:private|public|internal|protected)\s+(?:sealed\s+)?(?:partial\s+)?class\s", RegexOptions.Multiline);
        if (nestedMatch.Success)
            topLevel = modelText[..nestedMatch.Index];

        // public ... Name { get; } / => ... / { get; set; }
        var propMatches = Regex.Matches(topLevel,
            @"public\s+[A-Za-z_<>,\[\]?\. ]+?\s([A-Z][A-Za-z0-9_]*)\s*(=>|\{)");
        foreach (Match m in propMatches)
            names.Add(m.Groups[1].Value);

        // [ObservableProperty] private X _name;
        foreach (Match m in Regex.Matches(topLevel,
            @"\[ObservableProperty\]\s*(?:\[[^\]]*\]\s*)*private\s+[A-Za-z_<>,\[\]?\. ]+?_([A-Za-z0-9_]+);"))
        {
            var raw = m.Groups[1].Value;
            names.Add(char.ToUpperInvariant(raw[0]) + raw[1..]);
        }

        // [RelayCommand] private ... XxxYyyAsync( -> XxxCommand (toolkit strips Async)
        foreach (Match m in Regex.Matches(topLevel,
            @"\[RelayCommand(?:\([^\)]*\))?\]\s*(?:\[[^\]]*\]\s*)*private\s+(?:async\s+)?[A-Za-z_<>,\[\]?\. ]+?\s([A-Za-z0-9_]+)\s*\("))
        {
            var method = m.Groups[1].Value;
            if (method.EndsWith("Async", StringComparison.Ordinal))
                method = method[..^"Async".Length];
            names.Add(method + "Command");
        }

        return names.Distinct().ToList();
    }

    [Fact]
    public void LocalizationIndexer_NeverReturnsNull_SoFallbacksAreDead()
    {
        var indexer = ReadRepoFile("StudyDocumentManager", "Services", "LocalizationService.cs");
        Assert.Contains(@"return value ?? $""[{key}]"";", indexer);
    }
}
