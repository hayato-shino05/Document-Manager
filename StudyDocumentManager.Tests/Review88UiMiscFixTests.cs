using System.Globalization;
using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using StudyDocumentManager.Converters;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Data.Services;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using StudyDocumentManager.Views;
using NoteEntity = StudyDocumentManager.Core.Entities.PersonalNote;
using NoteView = StudyDocumentManager.Views.PersonalNote;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// PR #88 review findings [13][14][15][16][26][37][39][41][45][48][52][55].
/// Each test pins the behavior described in docs/qa/review-88-verify-ui-misc.md.
/// </summary>
public sealed class DeadlineTextConverterResetTests
{
    [Fact]
    public void MissingDeadline_RevertsForegroundInsteadOfKeepingThePreviousCellColor()
    {
        var result = DeadlineTextConverter.Instance.Convert(
            null, typeof(Avalonia.Media.IBrush), null, CultureInfo.InvariantCulture);

        Assert.Equal(AvaloniaProperty.UnsetValue, result);
    }

    [Fact]
    public void ScheduledDeadline_RevertsForegroundInsteadOfKeepingThePreviousCellColor()
    {
        var result = DeadlineTextConverter.Instance.Convert(
            DateTime.Today.AddDays(30), typeof(Avalonia.Media.IBrush), null, CultureInfo.InvariantCulture);

        Assert.Equal(AvaloniaProperty.UnsetValue, result);
    }
}

public sealed class ThemeBrushConverterSharedLookupTests
{
    [Fact]
    public void MissingToken_RevertsToUnsetInsteadOfDoingNothing()
    {
        var result = ThemeBrushConverter.Instance.Convert(
            "Review88_MissingBrushToken", typeof(Avalonia.Media.IBrush), null, CultureInfo.InvariantCulture);

        Assert.Equal(AvaloniaProperty.UnsetValue, result);
    }

    [Fact]
    public void Converter_ResolvesBrushesThroughTheSharedDeadlineBrushHelper()
    {
        var source = Review88UiMiscPaths.Read("StudyDocumentManager", "Converters", "ThemeBrushConverter.cs");

        Assert.Contains("DeadlineBrushResources.GetBrush", source);
        Assert.DoesNotContain("TryFindResource", source);
    }
}

internal static class Review88UiMiscPaths
{
    public static string RepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "StudyDocumentManager.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Solution root not found.");
    }

    public static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepoRoot(), .. parts]));
}

public sealed class PersonalNoteLocalizationRefreshTests
{
    [Fact]
    public void TypeFilterLabels_RefreshWhenLanguageChanges()
    {
        var localization = new StubLocalizationService();
        var model = new PersonalNoteModel(
            new EmptyPersonalNoteRepository(),
            new RecordingDialogService(),
            new StubNavigationService(),
            localization);
        var initialFilters = model.TypeFilters;
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        localization.SetLanguage(SupportedLanguage.English);

        Assert.Contains(nameof(PersonalNoteModel.TypeFilters), changes);
        Assert.NotSame(initialFilters, model.TypeFilters);
        Assert.Equal("all", model.SelectedTypeFilter);
    }

    [Fact]
    public void TypeFilterLabels_StopRefreshingAfterDispose()
    {
        var localization = new StubLocalizationService();
        var model = new PersonalNoteModel(
            new EmptyPersonalNoteRepository(),
            new RecordingDialogService(),
            new StubNavigationService(),
            localization);
        model.Dispose();
        var changes = new List<string?>();
        model.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        localization.SetLanguage(SupportedLanguage.Vietnamese);

        Assert.DoesNotContain(nameof(PersonalNoteModel.TypeFilters), changes);
    }

    private sealed class EmptyPersonalNoteRepository : IPersonalNoteRepository
    {
        public IReadOnlyList<NoteEntity> GetNotes(int documentId, bool includeDeleted = false) => [];
        public string? GetNote(int documentId) => null;
        public bool SaveNote(int documentId, string content) => false;
        public bool DeleteNote(int documentId) => false;
    }
}

public sealed class PersonalNoteFilterAccessibilityTests
{
    [AvaloniaFact]
    public void TypeFilterComboBox_HasLocalizedAccessibleName()
    {
        var localization = new LocalizationService();
        Application.Current!.Resources["Loc"] = localization;
        var view = new NoteView();
        var window = new Window { Content = view };

        try
        {
            window.Show();

            var filter = view.GetVisualDescendants().OfType<ComboBox>()
                .Single(combo => AutomationProperties.GetAutomationId(combo) == "PersonalNote_TypeFilter");

            Assert.Equal(
                localization["PersonalNote_Type"],
                filter.GetValue(AutomationProperties.NameProperty));
        }
        finally
        {
            window.Close();
        }
    }
}

public sealed class AnalyticsUnconfiguredEndpointTests
{
    [Fact]
    public async Task MissingBaseAddress_IsSilentConfigurationState_NotAFailure()
    {
        var log = new FakeLog();
        var handler = new CountingHandler();
        using var client = new HttpClient(handler);
        var service = new AnalyticsService(client, new IdentityStub(), new StubPlatformInfo(), log);

        await service.CaptureAsync("app_opened");

        Assert.Null(client.BaseAddress);
        Assert.Equal(0, handler.RequestCount);
        Assert.Equal(0, service.FailedCaptureCount);
        Assert.Empty(log.Entries);
    }

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        }
    }

    private sealed class IdentityStub : IInstallationIdentityService
    {
        public string GetInstallationId() => "installation-123";
        public void DeleteInstallationId() { }
    }
}

public sealed class CrashLoggerByteCapTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"sdm_crash_bytes_{Guid.NewGuid():N}");

    public CrashLoggerByteCapTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        CrashLogger.SetLogDirectory(null);
        try { Directory.Delete(_directory, recursive: true); }
        catch { /* best effort cleanup */ }
    }

    [Fact]
    public void SingleAsciiEntryLargerThanCap_IsTruncatedSoTheFileStaysWithinTheByteLimit()
    {
        CrashLogger.SetLogDirectory(_directory);

        CrashLogger.Log("oversize", new string('x', (int)CrashLogger.MaxFileBytes + 4096));

        var length = new FileInfo(CrashLogger.LogPath).Length;
        Assert.True(length <= CrashLogger.MaxFileBytes, $"crash.log is {length} bytes, cap {CrashLogger.MaxFileBytes}.");
    }

    [Fact]
    public void MultiByteEntry_IsCutOnACharacterBoundary_AndRemainsValidUtf8()
    {
        CrashLogger.SetLogDirectory(_directory);

        CrashLogger.Log("oversize-multibyte", new string('日', 600_000));

        var bytes = File.ReadAllBytes(CrashLogger.LogPath);
        Assert.True(bytes.Length <= CrashLogger.MaxFileBytes);
        var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
            .GetString(bytes);
        Assert.Contains("[truncated]", text);
    }
}

public sealed class DuplicateMatchLocalizationRefreshTests : DatabaseTestBase
{
    [Fact]
    public async Task MatchInfo_RecomputesWhenLanguageChangesAfterScan()
    {
        Repo.Add(new StudyDocument { Name = "Same name", FilePath = "C:/review88/dup-one.pdf" });
        Repo.Add(new StudyDocument { Name = "same name", FilePath = "C:/review88/dup-two.pdf" });
        var localization = new LocalizationService();
        var model = new DuplicateDetectionModel(
            Repo,
            new RecordingDialogService(),
            localization,
            new DuplicateReviewService(Db, localization));

        await model.ScanDuplicatesCommand.ExecuteAsync(null);

        var group = Assert.Single(model.DuplicateGroups);
        var japanese = group.MatchInfo;

        localization.SetLanguage(SupportedLanguage.English);

        Assert.NotEqual(japanese, group.MatchInfo);
        Assert.Equal(string.Format(localization["Duplicate_Match_ExactName"], 2), group.MatchInfo);
    }

    [Fact]
    public async Task MatchInfo_NotifiesItsBoundViewWhenLanguageChanges()
    {
        Repo.Add(new StudyDocument { Name = "Notify name", FilePath = "C:/review88/notify-one.pdf" });
        Repo.Add(new StudyDocument { Name = "notify name", FilePath = "C:/review88/notify-two.pdf" });
        var localization = new LocalizationService();
        var model = new DuplicateDetectionModel(
            Repo,
            new RecordingDialogService(),
            localization,
            new DuplicateReviewService(Db, localization));
        await model.ScanDuplicatesCommand.ExecuteAsync(null);
        var changes = new List<string?>();
        model.DuplicateGroups[0].PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        localization.SetLanguage(SupportedLanguage.English);

        Assert.Contains(nameof(DuplicateGroup.MatchInfo), changes);
    }
}

public sealed class BulkDeleteSubjectTerminologyTests
{
    [Fact]
    public void SubjectColumnAndBulkEditUseTheSameCategoryTerm()
    {
        var xaml = Review88UiMiscPaths.Read("StudyDocumentManager", "Views", "BulkDelete.axaml");

        Assert.DoesNotContain("AddEdit_LblSubject", xaml);
        Assert.Contains("Header=\"{loc:Localize BulkDelete_ColSubject}\"", xaml);
    }
}

public sealed class TreeMapBlockSizingTests
{
    [Fact]
    public void BlocksUseMinimumSizeBindingsSoThreeTextLinesAreNotClipped()
    {
        var xaml = Review88UiMiscPaths.Read("StudyDocumentManager", "Views", "TreeMap.axaml");

        Assert.Contains("MinWidth=\"{Binding BlockWidth}\"", xaml);
        Assert.Contains("MinHeight=\"{Binding BlockHeight}\"", xaml);
        Assert.DoesNotContain(" Width=\"{Binding BlockWidth}\"", xaml);
        Assert.DoesNotContain(" Height=\"{Binding BlockHeight}\"", xaml);
    }
}

public sealed class AddEditDiscardTitleTests
{
    [Fact]
    public async Task CancelWithDirtyForm_ShowsTheUnsavedChangesTitle()
    {
        var dialog = new RecordingDialogService { ConfirmResult = true };
        var model = new AddEditModel(
            new EmptyDocumentRepository(),
            new EmptyCategoryRepository(),
            dialog,
            new StubFileDialogService(),
            new StubNavigationService(),
            new StubLocalizationService())
        {
            Name = "Draft"
        };

        await model.CancelCommand.ExecuteAsync(null);

        var confirm = Assert.Single(dialog.Timeline, entry => entry.StartsWith("confirm|", StringComparison.Ordinal));
        Assert.StartsWith("confirm|AddEdit_DiscardTitle|", confirm);
    }

    private sealed class EmptyDocumentRepository : IDocumentRepository
    {
        public List<StudyDocument> GetAll() => [];
        public StudyDocument? GetById(int id) => null;
        public List<StudyDocument> Search(string keyword) => [];
        public List<StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [];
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

public sealed class GitIgnoreScratchPatternTests
{
    [Fact]
    public void ScratchPatterns_AreAnchoredToTheRepositoryRoot()
    {
        var lines = Review88UiMiscPaths.Read(".gitignore")
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .ToList();

        Assert.Contains("/tmp/", lines);
        Assert.Contains("/PLAN.md", lines);
        Assert.Contains("/TODO.md", lines);
        Assert.DoesNotContain("tmp/", lines);
        Assert.DoesNotContain("PLAN.md", lines);
        Assert.DoesNotContain("TODO.md", lines);
    }
}
