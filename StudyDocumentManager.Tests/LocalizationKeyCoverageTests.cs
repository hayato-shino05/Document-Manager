using System.Text.RegularExpressions;
using System.Xml.Linq;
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
        var referenced = CollectReferencedKeys(Path.Combine(GetSolutionRoot(), "StudyDocumentManager"));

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

    private static Dictionary<string, SortedSet<string>> CollectReferencedKeys(string productDirectory)
    {
        var xamlPattern = new Regex(@"\{loc:Localize\s+([A-Za-z_][A-Za-z0-9_]*)");
        var codePatterns = new[]
        {
            new Regex(@"(?<![\w.])(?:_loc|loc|localization|Loc)\s*\[\s*""([^""]+)""\s*\]"),
            new Regex(@"\bGetString\s*\(\s*""([^""]+)""")
        };

        var result = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);

        foreach (var path in Directory.EnumerateFiles(productDirectory, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(path);
            if (extension != ".axaml" && extension != ".cs")
                continue;

            var relative = Path.GetRelativePath(productDirectory, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                continue;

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
