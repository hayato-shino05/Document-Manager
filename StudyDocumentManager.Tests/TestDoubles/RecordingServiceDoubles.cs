using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;

namespace StudyDocumentManager.Tests.TestDoubles;

/// <summary>
/// Scriptable IVersionedBackupService for Recovery Center model tests; no filesystem access.
/// </summary>
public sealed class StubVersionedBackupService : IVersionedBackupService
{
    public string BackupDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "sdm_stub_backups");

    public int RetentionCount { get; set; } = 10;

    public Func<IReadOnlyList<BackupVersionInfo>>? ListHandler { get; set; }

    public Func<BackupVersionInfo?>? CreateHandler { get; set; }

    public int ConcurrentLoads { get; private set; }

    public int MaxConcurrentLoads { get; private set; }

    public IReadOnlyList<BackupVersionInfo> ListVersions()
    {
        ConcurrentLoads++;
        MaxConcurrentLoads = Math.Max(MaxConcurrentLoads, ConcurrentLoads);
        try
        {
            return ListHandler?.Invoke() ?? [];
        }
        finally
        {
            ConcurrentLoads--;
        }
    }

    public BackupVersionInfo? GetLatest() => ListVersions().FirstOrDefault();

    public BackupVersionInfo? CreateVersion() => CreateHandler?.Invoke();

    public RestorePlan? PlanRestore(string sourcePath) => null;

    public RestoreOutcome Restore(string sourcePath) => new(false, RestartRequired: false, ErrorKey: null);

    public int PruneRetention() => 0;

    public int EnsureFreshBackup(TimeSpan maxAge) => 0;
}

/// <summary>
/// Records every dialog interaction into a shared timeline so tests can assert
/// message content and ordering against other services (e.g. lifecycle shutdown).
/// </summary>
public sealed class RecordingDialogService(List<string>? timeline = null) : IDialogService
{
    public List<string> Timeline { get; } = timeline ?? new List<string>();

    public bool ConfirmResult { get; set; }

    public string? InputResult { get; set; }

    public Task ShowMessageAsync(string title, string message)
    {
        Timeline.Add($"message|{title}|{message}");
        return Task.CompletedTask;
    }

    public Task ShowErrorAsync(string title, string message)
    {
        Timeline.Add($"error|{title}|{message}");
        return Task.CompletedTask;
    }

    public Task<bool> ShowConfirmAsync(string title, string message)
        => ShowConfirmAsync(title, message, "OK");

    public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false)
    {
        Timeline.Add($"confirm|{title}|{message}|{confirmText}|danger={isDanger}");
        return Task.FromResult(ConfirmResult);
    }

    public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "")
    {
        Timeline.Add($"input|{title}|{label}");
        return Task.FromResult(InputResult);
    }
}

/// <summary>
/// Records shutdown calls into the shared timeline for ordering assertions.
/// </summary>
public sealed class RecordingLifecycleService(List<string>? timeline = null) : IApplicationLifecycleService
{
    public List<string> Timeline { get; } = timeline ?? new List<string>();

    public int ShutdownCount { get; private set; }

    public void Shutdown()
    {
        ShutdownCount++;
        Timeline.Add("shutdown");
    }
}

public sealed class StubFileDialogService(string? openFileResult = null) : IFileDialogService
{
    public Task<string?> ShowOpenFileAsync(string title, string? filter = null)
        => Task.FromResult(openFileResult);

    public Task<string?> ShowOpenFolderAsync(string title)
        => Task.FromResult<string?>(null);

    public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null)
        => Task.FromResult<string?>(null);
}

public sealed class StubNavigationService : INavigationService
{
    public List<string> Navigated { get; } = new();

    public bool CanGoBack => false;

    public void NavigateTo(string viewKey) => Navigated.Add(viewKey);

    public void NavigateTo(string viewKey, object? parameter) => Navigated.Add(viewKey);

    public void GoBack()
    {
    }
}

public sealed class StubProcessLauncherService : IProcessLauncherService
{
    public bool ThrowOnOpenFolder { get; set; }

    public List<string> OpenedFiles { get; } = new();
    public List<string> OpenedFolders { get; } = new();
    public List<string> OpenedUrls { get; } = new();
    public List<string> Revealed { get; } = new();

    public void OpenFile(string filePath) => OpenedFiles.Add(filePath);

    public void OpenFolder(string folderPath)
    {
        if (ThrowOnOpenFolder)
            throw new IOException("launch failed");
        OpenedFolders.Add(folderPath);
    }

    public void RevealInExplorer(string filePath) => Revealed.Add(filePath);

    public void OpenUrl(string url) => OpenedUrls.Add(url);
}

public sealed class StubClipboardService : IClipboardService
{
    public List<string> Copied { get; } = new();

    public Task SetTextAsync(string text)
    {
        Copied.Add(text);
        return Task.CompletedTask;
    }
}

public sealed class StubPlatformInfo(bool isLinux = false) : IPlatformInfo
{
    public bool IsLinux => isLinux;

    public string AnalyticsPlatform => "Test";
}

/// <summary>
/// Returns format templates for keys under assertion and the raw key otherwise,
/// so formatted messages stay deterministic without loading resx resources.
/// </summary>
public sealed class KeyLocalizationService : ILocalizationService
{
    private static readonly Dictionary<string, string> Templates = new(StringComparer.Ordinal)
    {
        ["RC_ConfirmRestoreMessage"] = "restore {0}|count {1}|db {2}",
    };

    public string this[string key]
        => Templates.TryGetValue(key, out var template) ? template : key;

    public SupportedLanguage CurrentLanguage => SupportedLanguage.Japanese;

    public void SetLanguage(SupportedLanguage language)
    {
    }

    public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = Array.Empty<SupportedLanguage>();

#pragma warning disable CS0067 // Test stub: subscribers are never notified by design.
    public event EventHandler? LanguageChanged;
#pragma warning restore CS0067
}

public sealed class StubLocalizationService(SupportedLanguage initial = SupportedLanguage.Japanese) : ILocalizationService
{
    public string this[string key] => key;

    public SupportedLanguage CurrentLanguage { get; set; } = initial;

    public void SetLanguage(SupportedLanguage language)
    {
        CurrentLanguage = language;
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<SupportedLanguage> AvailableLanguages { get; } = Enum.GetValues<SupportedLanguage>();

    public event EventHandler? LanguageChanged;
}

/// <summary>
/// In-memory duplicate detection stub mirroring DuplicateReviewService's
/// 3-tier engine: exact path, then name+size, then name.
/// </summary>
public sealed class StubDuplicateReviewService : IDuplicateReviewService
{
    public DuplicateMergePreview? LastPreview { get; private set; }

    public IReadOnlyList<DuplicateReviewGroup> DetectDuplicates(IReadOnlyList<StudyDocument> documents)
    {
        var activeDocs = documents.Where(d => !d.IsDeleted).ToList();
        var groups = new List<DuplicateReviewGroup>();
        var handledIds = new HashSet<int>();

        groups.AddRange(activeDocs
            .Where(d => !string.IsNullOrWhiteSpace(d.FilePath))
            .GroupBy(d => d.FilePath.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => new DuplicateReviewGroup(
                GroupKey: $"path:{g.Key}",
                Reason: DuplicateMatchReason.ExactPath,
                MatchDescription: $"path:{g.Count()}",
                Candidates: g.ToList())));
        foreach (var doc in groups.SelectMany(g => g.Candidates))
            handledIds.Add(doc.Id);

        groups.AddRange(activeDocs
            .Where(d => !handledIds.Contains(d.Id) && !string.IsNullOrWhiteSpace(d.Name))
            .GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => new DuplicateReviewGroup(
                GroupKey: $"name:{g.Key}",
                Reason: DuplicateMatchReason.ExactName,
                MatchDescription: $"name:{g.Count()}",
                Candidates: g.ToList())));

        return groups;
    }

    public DuplicateMergePreview BuildMergePreview(int survivorId, IReadOnlyList<int> duplicateIds)
    {
        LastPreview = new DuplicateMergePreview(
            Survivor: new StudyDocument { Id = survivorId },
            DocumentsToMerge: [],
            TransferredNotesCount: 0,
            MergedTags: [],
            TransferredCollectionsCount: 0,
            TransferredRelationsCount: 0);
        return LastPreview;
    }
}
