using System.Text.RegularExpressions;
using System.Xml.Linq;
using StudyDocumentManager.Core.Entities;
using Xunit;

namespace StudyDocumentManager.Tests;

public class LocalizationKeyCoverageTests
{
    private static readonly string[] ResourceFiles =
    [
        "Strings.resx",
        "Strings.en.resx",
        "Strings.vi.resx",
        "Strings.zh.resx"
    ];

    [Fact]
    public void ProductSources_ReferenceOnlyKeysPresentInEveryResourceFile()
    {
        var referenced = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var source in new[]
        {
            Path.Combine(GetSolutionRoot(), "StudyDocumentManager"),
            Path.Combine(GetSolutionRoot(), "StudyDocumentManager.Data")
        })
        {
            foreach (var (key, sites) in CollectReferencedKeys(source))
            {
                if (!referenced.TryGetValue(key, out var merged))
                    referenced[key] = merged = new SortedSet<string>(StringComparer.Ordinal);
                merged.UnionWith(sites);
            }
        }

        Assert.True(referenced.Count > 100, "Key scan found too few references; the scanner is likely broken.");

        var missing = new List<string>();
        foreach (var file in ResourceFiles)
        {
            var available = LoadResourceKeys(file);
            foreach (var (key, sites) in referenced)
            {
                if (!available.Contains(key))
                    missing.Add($"{file}: {key} (used by {string.Join(", ", sites.Take(3))})");
            }
        }

        Assert.True(
            missing.Count == 0,
            "Localization keys referenced by product code are missing from resource files:\n" + string.Join("\n", missing));
    }

    /// <summary>
    /// <c>$"ImportInbox_State_{state}"</c> のような補間キーは文字列リテラルとして
    /// 走査できないため、実行時の各プレフィックスが生成し得る具体キーを宣言する。
    /// 各グループは、それを供給する enum／定数と 4 つの resx すべてに対して検証する。
    /// これらの供給元にメンバーを追加したら、ここにもリソースキーを追加する必要がある。
    /// </summary>
    [Fact]
    public void DynamicKeyGroups_DeclareEveryPossibleKey_AndAllFourResourcesContainThem()
    {
        var groups = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["ImportInbox_State_"] =
                Enum.GetNames<ImportInboxState>().Select(name => $"ImportInbox_State_{name}").ToArray(),
            ["Note_Type_"] =
                NoteType.All.Select(type => $"Note_Type_{type}").ToArray(),
            ["RelatedDocs_RelationType_"] =
                new[] { "related", "reference", "supplement", "prerequisite", "sequel" }
                    .Select(type => $"RelatedDocs_RelationType_{type}").ToArray(),
        };

        // 重複レビューサービスは Describe("Duplicate_Match_...") 経由でキーを組み立てる。
        groups["Duplicate_Match_"] =
            Enum.GetNames<DuplicateMatchReason>().Select(reason => $"Duplicate_Match_{reason}").ToArray();

        AssertDynamicPrefixesAreDeclared(Path.Combine(GetSolutionRoot(), "StudyDocumentManager"), groups);
        AssertDynamicPrefixesAreDeclared(Path.Combine(GetSolutionRoot(), "StudyDocumentManager.Data"), groups);

        foreach (var file in ResourceFiles)
        {
            var available = LoadResourceKeys(file);
            var missing = groups
                .SelectMany(group => group.Value)
                .Where(key => !available.Contains(key))
                .ToList();
            Assert.True(missing.Count == 0, $"{file} is missing dynamic keys: {string.Join(", ", missing)}");
        }

        // PersonalNote_FilterAll は、ノート種別 converter が Note_Type_ プレフィックス外で
        // 割り当てる唯一のキー。
        foreach (var file in ResourceFiles)
            Assert.Contains("PersonalNote_FilterAll", LoadResourceKeys(file));
    }

    private static void AssertDynamicPrefixesAreDeclared(
        string productDirectory, IReadOnlyDictionary<string, string[]> groups)
    {
        var prefixPattern = new Regex(@"\[\s*\$""([A-Za-z0-9_]+_)\{");
        var undeclared = new List<string>();

        foreach (var path in EnumerateProductFiles(productDirectory))
        {
            var text = File.ReadAllText(path);
            foreach (Match match in prefixPattern.Matches(text))
            {
                if (!groups.ContainsKey(match.Groups[1].Value))
                    undeclared.Add($"{Path.GetRelativePath(productDirectory, path)}: {match.Groups[1].Value}");
            }
        }

        Assert.True(undeclared.Count == 0,
            "Interpolated localization prefixes without a declared key group:\n" + string.Join("\n", undeclared));
    }

    private static IEnumerable<string> EnumerateProductFiles(string productDirectory)
    {
        foreach (var path in Directory.EnumerateFiles(productDirectory, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(path);
            if (extension != ".axaml" && extension != ".cs")
                continue;

            var relative = Path.GetRelativePath(productDirectory, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                continue;

            yield return path;
        }
    }

    private static Dictionary<string, SortedSet<string>> CollectReferencedKeys(string productDirectory)
    {
        var xamlPattern = new Regex(@"\{loc:Localize\s+([A-Za-z_][A-Za-z0-9_]*)");
        var codePatterns = new[]
        {
            new Regex(@"(?<![\w.])(?:_loc|loc|localization|Loc)\s*\[\s*""([^""]+)""\s*\]"),
            new Regex(@"\bGetString\s*\(\s*""([^""]+)"""),
            // 小さなヘルパー経由のキー。例: DuplicateReviewService.Describe("Duplicate_Match_ExactPath", n)。
            new Regex(@"\bDescribe\s*\(\s*""([^""]+)""")
        };

        var result = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);

        foreach (var path in EnumerateProductFiles(productDirectory))
        {
            var extension = Path.GetExtension(path);
            var relative = Path.GetRelativePath(productDirectory, path);
            var text = File.ReadAllText(path);
            var patterns = extension == ".axaml" ? [xamlPattern] : codePatterns;
            foreach (var pattern in patterns)
            {
                foreach (Match match in pattern.Matches(text))
                {
                    if (!result.TryGetValue(match.Groups[1].Value, out var sites))
                    {
                        sites = new SortedSet<string>(StringComparer.Ordinal);
                        result[match.Groups[1].Value] = sites;
                    }
                    sites.Add(relative);
                }
            }
        }

        return result;
    }

    private static HashSet<string> LoadResourceKeys(string fileName)
    {
        var path = Path.Combine(GetSolutionRoot(), "StudyDocumentManager", "Resources", fileName);
        var document = XDocument.Load(path);

        return document.Root!
            .Elements("data")
            .Select(element => element.Attribute("name")!.Value)
            .ToHashSet(StringComparer.Ordinal);
    }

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
