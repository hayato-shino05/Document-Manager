using System.Text.RegularExpressions;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Phase 20 (G11): the desktop payload contract and the admin web contract must
/// agree on the platform enum and the event allowlist, and every allowlisted
/// event must have a real call site (LIM-02/LIM-03/SYS-11).
/// </summary>
public sealed class Phase20AnalyticsContractTests
{
    [Fact]
    public void PlatformInfo_AnalyticsPlatform_IsAcceptedByAdminContract()
    {
        var adminPlatforms = ParseTypeScriptArray(ReadAdminContract(), "ALLOWED_PLATFORMS");

        Assert.NotEmpty(adminPlatforms);
        Assert.Contains(new PlatformInfo().AnalyticsPlatform, adminPlatforms);
    }

    [Fact]
    public void AnalyticsAllowlist_MatchesAdminContractExactly()
    {
        var adminEvents = ParseTypeScriptArray(ReadAdminContract(), "ALLOWED_EVENT_NAMES");

        Assert.Equal(
            adminEvents.OrderBy(name => name, StringComparer.Ordinal),
            AnalyticsService.AllowedEventNames.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void EveryAllowlistedEvent_HasAProductCallSite()
    {
        var productDirectory = Path.Combine(GetSolutionRoot(), "StudyDocumentManager");
        var callSites = new HashSet<string>(StringComparer.Ordinal);

        foreach (var path in Directory.EnumerateFiles(productDirectory, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(productDirectory, path);
            if (relative.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
                continue;
            if (Path.GetFileName(path) == "AnalyticsService.cs")
                continue;

            foreach (Match match in Regex.Matches(File.ReadAllText(path), @"(?:AnalyticsDispatch\.Capture|CaptureAsync)\(\s*[^,)]+,\s*""([a-z_]+)"""))
                callSites.Add(match.Groups[1].Value);
        }

        var missing = AnalyticsService.AllowedEventNames.Where(name => !callSites.Contains(name)).ToList();
        Assert.True(missing.Count == 0, "Allowlisted events without a product call site: " + string.Join(", ", missing));
    }

    private static string[] ParseTypeScriptArray(string source, string constantName)
    {
        var block = Regex.Match(source, constantName + @"\s*=\s*\[(.*?)\]", RegexOptions.Singleline);
        Assert.True(block.Success, $"{constantName} not found in admin/lib/analytics-contract.ts");
        return Regex.Matches(block.Groups[1].Value, @"""([^""]+)""")
            .Select(match => match.Groups[1].Value)
            .ToArray();
    }

    private static string ReadAdminContract()
        => File.ReadAllText(Path.Combine(GetSolutionRoot(), "admin", "lib", "analytics-contract.ts"));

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

/// <summary>
/// Phase 20: the shared path-conflict resolver must reach the UI as the two
/// specific duplicate messages instead of the generic save error.
/// </summary>
public sealed class Phase20PathConflictUiTests
{
    [Fact]
    public void ImportPathConflict_PreCheckClassifiesActivePathWithoutAttemptingInsert()
    {
        var repository = new ConflictDocumentRepository(DocumentPathConflict.DuplicateActive);
        var service = new DroppedFileImportService(repository);

        var outcome = service.SaveDocument(new StudyDocument { Name = "Copy", FilePath = "C:/phase20/active.pdf" });

        Assert.Equal(DocumentImportOutcome.SkippedDuplicate, outcome);
        Assert.Empty(repository.AddedDocuments);
    }
    [Theory]
    [InlineData(DocumentPathConflict.DuplicateActive, "AddEdit_PathDuplicateActive")]
    [InlineData(DocumentPathConflict.DuplicateInBin, "AddEdit_PathDuplicateInBin")]
    public async Task AddEdit_SaveWithConflictingPath_ShowsPathSpecificMessage(
        DocumentPathConflict conflict, string expectedKey)
    {
        var repository = new ConflictDocumentRepository(conflict);
        var dialog = new RecordingDialogService();
        var navigation = new StubNavigationService();
        var model = new AddEditModel(
            repository,
            new EmptyCategoryRepository(),
            dialog,
            new StubFileDialogService(),
            navigation,
            new StubLocalizationService());
        model.Name = "Duplicate";
        model.FilePath = "C:/phase20/duplicate.pdf";

        await model.SaveCommand.ExecuteAsync(null);

        Assert.Contains($"error|Dialog_Error|{expectedKey}", dialog.Timeline);
        Assert.Empty(repository.AddedDocuments);
        Assert.Empty(navigation.Navigated);
    }

    private sealed class ConflictDocumentRepository(DocumentPathConflict conflict) : IDocumentRepository
    {
        public List<StudyDocument> AddedDocuments { get; } = [];

        public DocumentPathConflict FindPathConflict(string? filePath, int? excludeDocumentId = null) => conflict;

        public List<StudyDocument> GetAll() => [];
        public StudyDocument? GetById(int id) => null;
        public List<StudyDocument> Search(string keyword) => [];
        public List<StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [];
        public bool Add(StudyDocument document) => false;
        public bool AddWithCatalogs(StudyDocument document)
        {
            AddedDocuments.Add(document);
            return true;
        }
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

    private sealed class EmptyCategoryRepository : ICategoryRepository
    {
        public List<string> GetAllSubjects() => [];
        public List<string> GetAllTypes() => [];
        public List<(string Name, int Count)> GetSubjectsWithCount() => [];
        public List<(string Name, int Count)> GetTypesWithCount() => [];
        public bool AddSubject(string name) => false;
        public bool AddType(string name) => false;
        public bool UpdateSubjectName(string oldName, string newName) => false;
        public bool UpdateTypeName(string oldName, string newName) => false;
        public bool DeleteDocumentsBySubject(string subjectName) => false;
        public bool DeleteDocumentsByType(string typeName) => false;
        public int GetTotalDocumentCount() => 0;
    }
}
