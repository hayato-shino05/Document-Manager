using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Services;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// SCR-13 / C-6: the catch-up scan must not block the caller, must cap the
/// number of inbox inserts per batch, and must skip temporary/unsupported
/// files shared with drag-drop via FileTypeDetector.
/// </summary>
public sealed class WatchedFolderScanPhase19Tests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"sdm_scan19_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private sealed class NoopAdapter : IFileSystemWatcherAdapter
    {
        public string FolderPath => string.Empty;
        public bool IncludeSubdirectories => true;
        public bool EnableRaisingEvents { get; set; }
        public event EventHandler<FileSystemWatcherActivityEventArgs>? FileCreated
        {
            add { }
            remove { }
        }
        public event EventHandler<FileSystemWatcherErrorEventArgs>? WatcherError
        {
            add { }
            remove { }
        }
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    private sealed class AdapterFactory(IFileSystemWatcherAdapter adapter) : IFileSystemWatcherAdapterFactory
    {
        public IFileSystemWatcherAdapter Create(string folderPath, bool includeSubdirectories) => adapter;
    }

    private sealed class RecordingInbox : IImportInboxRepository
    {
        private readonly object _gate = new();
        private readonly HashSet<string> _sources = new(StringComparer.OrdinalIgnoreCase);
        public List<ImportInboxItem> Added { get; } = new();

        // Held open by BlockFirstAdd so the test can prove the caller does not
        // wait for the background scan to finish.
        public ManualResetEventSlim? FirstAddGate { get; set; }
        public ManualResetEventSlim FirstAddEntered { get; } = new(false);

        public IReadOnlyList<ImportInboxItem> GetAll(bool includeProcessed = false) => Added;
        public ImportInboxItem? GetById(int id) => null;

        public int Add(ImportInboxItem item)
        {
            FirstAddEntered.Set();
            FirstAddGate?.Wait(TimeSpan.FromSeconds(15));
            lock (_gate)
            {
                if (_sources.Add(item.SourcePath))
                    Added.Add(item);
            }
            return Added.Count;
        }

        public bool Update(ImportInboxItem item) => true;
        public bool UpdateState(int id, ImportInboxState state, string? failureCode = null) => true;
        public int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes) => 0;
    }

    private sealed class NoopFolderRepo : IWatchedFolderRepository
    {
        public IReadOnlyList<WatchedFolder> GetAll() => [];
        public IReadOnlyList<WatchedFolder> GetEnabled() => [];
        public WatchedFolder? GetByPath(string folderPath) => null;
        public int Add(WatchedFolder item) => 0;
        public bool Update(WatchedFolder item) => true;
        public bool Delete(int id) => true;
        public bool SetEnabled(int id, bool enabled) => true;
        public bool RecordScan(int id, DateTime scannedAt) => true;
    }

    private static WatchedFolderWatcher Build(string dir, IImportInboxRepository inbox)
        => new(
            new WatchedFolder { Id = 1, FolderPath = dir, Enabled = true, IncludeSubdirectories = true },
            inbox, new NoopFolderRepo(), new AdapterFactory(new NoopAdapter()), new FakeLog(),
            TimeSpan.FromHours(1));

    [Fact]
    public void ScanNow_SkipsTemporaryAndUnsupportedFiles()
    {
        var dir = TempDir();
        File.WriteAllText(Path.Combine(dir, "keep.pdf"), "x");
        File.WriteAllText(Path.Combine(dir, "keep.txt"), "x");
        File.WriteAllText(Path.Combine(dir, "skip.xyz"), "x");
        File.WriteAllText(Path.Combine(dir, "skip.tmp"), "x");
        File.WriteAllText(Path.Combine(dir, "~$locked.docx"), "x");
        var inbox = new RecordingInbox();
        using var watcher = Build(dir, inbox);

        watcher.ScanNow();

        Assert.Equal(2, inbox.Added.Count);
        Assert.All(inbox.Added, i => Assert.Equal(ImportInboxState.Pending, i.State));
        Assert.DoesNotContain(inbox.Added, i => i.SourcePath.EndsWith(".xyz"));
        Assert.DoesNotContain(inbox.Added, i => i.SourcePath.EndsWith(".tmp"));
        Assert.DoesNotContain(inbox.Added, i => i.SourcePath.Contains("~$"));
    }

    [Fact]
    public void ScanNow_CapsInsertsPerBatch_AtTheSharedLimit()
    {
        var dir = TempDir();
        for (var i = 0; i < 700; i++)
            File.WriteAllText(Path.Combine(dir, $"f{i:D4}.pdf"), "x");
        var inbox = new RecordingInbox();
        using var watcher = Build(dir, inbox);

        watcher.ScanNow();

        Assert.Equal(WatchedFolderWatcher.ScanBatchLimit, inbox.Added.Count);
    }

    [Fact]
    public void StartScanInBackground_ReturnsWithoutWaitingForTheScan()
    {
        var dir = TempDir();
        for (var i = 0; i < 50; i++)
            File.WriteAllText(Path.Combine(dir, $"bg{i:D3}.pdf"), "x");
        var inbox = new RecordingInbox { FirstAddGate = new ManualResetEventSlim(false) };
        using var watcher = Build(dir, inbox);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        watcher.StartScanInBackground();
        stopwatch.Stop();

        // The scan is blocked inside inbox.Add on a thread-pool thread, yet the
        // caller already returned well below the gate timeout.
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3),
            $"StartScanInBackground blocked the caller for {stopwatch.Elapsed}");

        Assert.True(inbox.FirstAddEntered.Wait(TimeSpan.FromSeconds(10)),
            "background scan never reached the inbox");
        Assert.True(watcher.IsRunning);

        inbox.FirstAddGate.Set();
    }

    [Fact]
    public void Start_StaysSynchronous_ForDeterministicUnitTests()
    {
        var dir = TempDir();
        File.WriteAllText(Path.Combine(dir, "sync.pdf"), "x");
        var inbox = new RecordingInbox();
        using var watcher = Build(dir, inbox);

        watcher.Start();

        // Sync Start completes the catch-up scan before returning.
        Assert.Single(inbox.Added);
    }
}
