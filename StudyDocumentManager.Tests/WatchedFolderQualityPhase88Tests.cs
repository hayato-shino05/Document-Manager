using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// PR #88 のレビュー指摘（watcher グループ）: バッチの継続、Stop のゲーティング、
/// RecordScan のゲーティング、フォルダごとの停止状態の分離、現在エンティティの解決、
/// Dashboard ドロップ経路での共有インポートポリシー。
/// </summary>
public sealed class WatchedFolderQualityPhase88Tests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"sdm_q88_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private sealed class NoopAdapter : IFileSystemWatcherAdapter
    {
        public string FolderPath => string.Empty;
        public bool IncludeSubdirectories => true;
        public bool EnableRaisingEvents { get; set; }
        public event EventHandler<FileSystemWatcherActivityEventArgs>? FileCreated { add { } remove { } }
        public event EventHandler<FileSystemWatcherErrorEventArgs>? WatcherError { add { } remove { } }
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
        // 最初の Add でブロックし、テストが Stop を差し込む窓を作る。
        public ManualResetEventSlim? FirstAddGate { get; set; }
        public ManualResetEventSlim FirstAddEntered { get; } = new(false);
        public Action? OnFirstAdd { get; set; }

        public IReadOnlyList<ImportInboxItem> GetAll(bool includeProcessed = false) => Added;
        public ImportInboxItem? GetById(int id) => null;
        public int Add(ImportInboxItem item)
        {
            OnFirstAdd?.Invoke();
            FirstAddEntered.Set();
            FirstAddGate?.Wait(TimeSpan.FromMinutes(1));
            lock (_gate)
            {
                if (_sources.Add(item.SourcePath))
                    Added.Add(item);
            }
            return Added.Count;
        }
        public bool Update(ImportInboxItem item) => true;
        public bool UpdateState(int id, ImportInboxState state, string? failureCode = null, ImportInboxState? expectedState = null) => true;
        public int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes) => 0;
    }

    private sealed class RecordingFolderRepo : IWatchedFolderRepository
    {
        public bool RecordScanResult { get; set; } = true;
        public int RecordScanCalls { get; private set; }
        public IReadOnlyList<WatchedFolder> GetAll() => [];
        public IReadOnlyList<WatchedFolder> GetEnabled() => [];
        public WatchedFolder? GetByPath(string folderPath) => null;
        public int Add(WatchedFolder item) => 0;
        public bool Update(WatchedFolder item) => true;
        public bool Delete(int id) => true;
        public bool SetEnabled(int id, bool enabled) => true;
        public bool RecordScan(int id, DateTime scannedAt)
        {
            RecordScanCalls++;
            return RecordScanResult;
        }
    }

    private static WatchedFolderWatcher Build(string dir, IImportInboxRepository inbox, IWatchedFolderRepository? folders = null)
        => new(
            new WatchedFolder { Id = 1, FolderPath = dir, Enabled = true, IncludeSubdirectories = false },
            inbox, folders ?? new RecordingFolderRepo(), new AdapterFactory(new NoopAdapter()), new FakeLog(),
            TimeSpan.FromHours(1));

    // [0] 旧実装は 500 件で打ち切られ、501 件目以降が永久に回収されなかった。
    [Fact]
    public void ScanNow_ContinuesAllBatches_SoFilesBeyondTheLimitReachTheInbox()
    {
        var dir = TempDir();
        try
        {
            const int total = 1200; // > 2 * ScanBatchLimit
            for (var i = 0; i < total; i++)
                File.WriteAllText(Path.Combine(dir, $"f{i:D5}.pdf"), "x");
            var inbox = new RecordingInbox();
            using var watcher = Build(dir, inbox);

            watcher.ScanNow();

            Assert.Equal(total, inbox.Added.Count);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // [50] RecordScan が false を返したら ScanCompleted を発火しない。
    [Fact]
    public void ScanNow_DoesNotNotify_WhenRecordScanFails()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "doc.pdf"), "x");
            var repo = new RecordingFolderRepo { RecordScanResult = false };
            using var watcher = Build(dir, new RecordingInbox(), repo);
            var notified = 0;
            watcher.ScanCompleted += (_, _) => notified++;

            watcher.ScanNow();

            Assert.Equal(1, repo.RecordScanCalls);
            Assert.Equal(0, notified);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ScanNow_Notifies_WhenRecordScanSucceeds()
    {
        var dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "doc.pdf"), "x");
            using var watcher = Build(dir, new RecordingInbox());
            DateTime? notifiedAt = null;
            watcher.ScanCompleted += (_, at) => notifiedAt = at;

            watcher.ScanNow();

            Assert.NotNull(notifiedAt);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // [6] バックグラウンド scan が inbox.Add でブロック中に Stop されても、
    //     残りのバッチを enqueue し続けない。
    [Fact]
    public void BackgroundScan_StoppedMidFlight_DoesNotKeepEnqueuing()
    {
        var dir = TempDir();
        try
        {
            const int total = 1200;
            for (var i = 0; i < total; i++)
                File.WriteAllText(Path.Combine(dir, $"f{i:D5}.pdf"), "x");
            var inbox = new RecordingInbox { FirstAddGate = new ManualResetEventSlim(false) };
            using var watcher = Build(dir, inbox);

            watcher.StartScanInBackground();
            Assert.True(inbox.FirstAddEntered.Wait(TimeSpan.FromSeconds(10)),
                "background scan never reached the inbox");

            watcher.Stop();
            inbox.FirstAddGate.Set();

            // 最初のバッチだけが投入され、残りは Stop 後に流れない。
            Thread.Sleep(300);

            Assert.True(inbox.Added.Count <= WatchedFolderWatcher.ScanBatchLimit,
                $"Stop after the first batch must not enqueue the remainder; got {inbox.Added.Count}");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // [49] fallback は OtherType 定数と一致する（値を変えても追随する）。
    [Fact]
    public void Detect_FallbackMatchesTheOtherTypeConstant()
    {
        Assert.Equal(FileTypeDetector.OtherType, FileTypeDetector.Detect(".unknown-extension"));
        Assert.Equal(FileTypeDetector.OtherType, FileTypeDetector.DetectFromPath("C:\\docs\\tool.exe"));
    }

    // --- FolderWatchService: [25] 停止状態の分離、[31] 現在エンティティ ---

    private sealed class BackgroundScanWatcher : IWatchedFolderWatcher, IBackgroundScanWatcher
    {
        public bool Started { get; private set; }
        public bool Stopped { get; private set; }
        public bool Disposed { get; private set; }
        public bool IsRunning => Started && !Stopped && !Disposed;
        public IReadOnlyList<string> FailedPaths => Array.Empty<string>();
        public event EventHandler? AdapterError;
        public event EventHandler<DateTime>? ScanCompleted;
        public void Start() => Started = true;
        public void Stop() => Stopped = true;
        public void RetryEnqueues() { }
        public void Dispose() => Disposed = true;
        public void StartScanInBackground() => Started = true;
        public void RaiseScanCompleted(DateTime at) => ScanCompleted?.Invoke(this, at);
    }

    private sealed class BackgroundScanFactory : IWatchedFolderWatcherFactory
    {
        public List<BackgroundScanWatcher> Created { get; } = new();
        public IWatchedFolderWatcher Create(WatchedFolder config)
        {
            var w = new BackgroundScanWatcher();
            Created.Add(w);
            return w;
        }
    }

    [Fact]
    public void RetryFolder_AfterGlobalStop_DoesNotRestartOtherStoppedFoldersOnReload()
    {
        var repo = new FakeWatchedFolderRepository();
        var factory = new BackgroundScanFactory();
        var service = new FolderWatchService(repo, factory, new FakeLog(), new FakeLocalizationService());
        var dirA = TempDir();
        var dirB = TempDir();
        try
        {
            repo.Add(new WatchedFolder { FolderPath = dirA, Enabled = true });
            repo.Add(new WatchedFolder { FolderPath = dirB, Enabled = true });
            service.Start();
            Assert.Equal(2, service.WatchingCount);

            service.StopWatching();
            Assert.True(service.IsStopped);

            // 個別 Retry はそのフォルダだけ再開し、全体停止は解除しない。
            service.RetryFolder(service.Folders[0].Id);
            Assert.Single(factory.Created, w => w.IsRunning);

            service.ReloadConfig();

            Assert.True(service.IsStopped);
            Assert.Single(factory.Created, w => w.IsRunning);
        }
        finally
        {
            Directory.Delete(dirA, true);
            Directory.Delete(dirB, true);
        }
    }

    [Fact]
    public void StartWatching_ClearsStopState_AndResumesAllFolders()
    {
        var repo = new FakeWatchedFolderRepository();
        var factory = new BackgroundScanFactory();
        var service = new FolderWatchService(repo, factory, new FakeLog(), new FakeLocalizationService());
        var dir = TempDir();
        try
        {
            repo.Add(new WatchedFolder { FolderPath = dir, Enabled = true });
            service.Start();
            service.StopWatching();

            service.StartWatching();

            Assert.False(service.IsStopped);
            Assert.True(service.IsWatching);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // [31] ReloadConfig で Folders が作り直されても、ScanCompleted は現在の
    //      インスタンスを更新する（detach された旧 item ではない）。
    [Fact]
    public void ScanCompleted_AfterReload_UpdatesCurrentItem_NotStale()
    {
        var repo = new FakeWatchedFolderRepository();
        var factory = new BackgroundScanFactory();
        var service = new FolderWatchService(repo, factory, new FakeLog(), new FakeLocalizationService());
        var dir = TempDir();
        try
        {
            repo.Add(new WatchedFolder { FolderPath = dir, Enabled = true });
            service.Start();
            var stale = service.Folders[0];

            service.ReloadConfig();
            var current = service.Folders[0];
            Assert.NotSame(stale, current);

            var scannedAt = new DateTime(2026, 1, 2, 3, 4, 5);
            factory.Created[0].RaiseScanCompleted(scannedAt);

            Assert.Equal(scannedAt, current.LastScanAt);
            Assert.Null(stale.LastScanAt);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // --- WatchedFolderModel: [38] CanStartWatching、[51] 通知の重複なし ---

    [Fact]
    public void CanStartWatching_IsTrueOnlyWhenFoldersExistAndNotWatching()
    {
        var repo = new FakeWatchedFolderRepository();
        var factory = new FakeWatchedFolderWatcherFactory();
        var service = new FolderWatchService(repo, factory, new FakeLog(), new FakeLocalizationService());
        var model = new WatchedFolderModel(service, new FakeNavigationService(), new FakeLocalizationService(), new FakeLog());
        var dir = TempDir();
        try
        {
            Assert.False(model.CanStartWatching);

            repo.Add(new WatchedFolder { FolderPath = dir, Enabled = true });
            model.Load();
            // 監視中は Start を無効にする（旧バグは HasFolders だけで有効化していた）。
            Assert.True(model.IsWatching);
            Assert.False(model.CanStartWatching);

            model.StopWatching();
            Assert.True(model.HasFolders);
            Assert.True(model.CanStartWatching);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CanStartWatching_RaisesPropertyChanged_OnServiceStateChange()
    {
        var repo = new FakeWatchedFolderRepository();
        var factory = new FakeWatchedFolderWatcherFactory();
        var service = new FolderWatchService(repo, factory, new FakeLog(), new FakeLocalizationService());
        var model = new WatchedFolderModel(service, new FakeNavigationService(), new FakeLocalizationService(), new FakeLog());
        var dir = TempDir();
        try
        {
            repo.Add(new WatchedFolder { FolderPath = dir, Enabled = true });
            model.Load();
            Assert.False(model.CanStartWatching);

            var changes = new List<string?>();
            model.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

            model.StopWatching();

            Assert.Contains(nameof(WatchedFolderModel.CanStartWatching), changes);
            Assert.True(model.CanStartWatching);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // --- BatchImportModel: [40] ドロップ拒否メッセージ、[59] SelectAll/DeselectAll ---

    private sealed class DroppedImportStub : IDroppedFileImportService
    {
        public List<string> BuiltPaths { get; } = new();
        public List<string> GetAvailableSubjects(IReadOnlyList<string> fallbackSubjects) => fallbackSubjects.ToList();
        public List<string> GetAvailableTypes(IReadOnlyList<string> fallbackTypes) => fallbackTypes.ToList();
        public StudyDocument BuildDocumentFromPath(string filePath)
        {
            BuiltPaths.Add(filePath);
            return new StudyDocument { Name = Path.GetFileNameWithoutExtension(filePath), FilePath = filePath, Type = "PDF" };
        }
        public DocumentImportOutcome SaveDocument(StudyDocument document) => DocumentImportOutcome.Imported;
    }

    private static BatchImportModel BuildBatchModel()
        => new(
            new FakeDialogServiceForBatch(),
            new FakeFileDialogService(),
            new FakeNavigationService(),
            new FakeLocalizationService(),
            new DroppedImportStub());

    [Fact]
    public async Task AddDroppedFilesAsync_UnsupportedFile_SetsInlineErrorInsteadOfSilentSkip()
    {
        var dir = TempDir();
        try
        {
            var unsupported = Path.Combine(dir, "tool.exe");
            File.WriteAllText(unsupported, "x");
            var model = BuildBatchModel();

            var added = await model.AddDroppedFilesAsync([unsupported]);

            Assert.Equal(0, added);
            Assert.Empty(model.Files);
            Assert.Equal("BatchImport_ScanError", model.ImportErrorMessage);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task AddDroppedFilesAsync_SupportedFile_LeavesErrorEmpty()
    {
        var dir = TempDir();
        try
        {
            var supported = Path.Combine(dir, "doc.pdf");
            File.WriteAllText(supported, "x");
            var model = BuildBatchModel();

            var added = await model.AddDroppedFilesAsync([supported]);

            Assert.Equal(1, added);
            Assert.Single(model.Files);
            Assert.Equal(string.Empty, model.ImportErrorMessage);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public async Task SelectAllAndDeselectAll_DoNotAddDuplicateCanImportNotifications()
    {
        var dir = TempDir();
        try
        {
            var a = Path.Combine(dir, "a.pdf");
            var b = Path.Combine(dir, "b.pdf");
            File.WriteAllText(a, "x");
            File.WriteAllText(b, "x");
            var model = BuildBatchModel();
            // TrackItem 経由で追加し、本番と同じ通知配線にする。
            await model.AddDroppedFilesAsync([a, b]);
            model.DeselectAllCommand.Execute(null);
            Assert.False(model.CanImport);

            // 各 item の IsSelected 変更で TrackItem が 1 回ずつ通知する。
            // 旧実装は SelectAll/DeselectAll が追加で 1 回通知していた。
            var canImportNotifies = 0;
            model.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(BatchImportModel.CanImport))
                    canImportNotifies++;
            };

            model.SelectAllCommand.Execute(null);

            Assert.All(model.Files, f => Assert.True(f.IsSelected));
            Assert.Equal(model.Files.Count, canImportNotifies);
            Assert.True(model.CanImport);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private sealed class FakeDialogServiceForBatch : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(false);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false) => Task.FromResult(false);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "") => Task.FromResult<string?>(null);
    }

    private sealed class FakeFileDialogService : IFileDialogService
    {
        public Task<string?> ShowOpenFileAsync(string title, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null) => Task.FromResult<string?>(null);
    }
}
