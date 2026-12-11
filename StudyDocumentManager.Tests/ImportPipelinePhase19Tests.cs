using System.Globalization;
using System.Reflection;
using Microsoft.Data.Sqlite;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// G10 / SCR-13 / SYS-09 Phase 19: インポートパイプラインのライフサイクル。
/// 共有のファイル種別ポリシー、受信箱の状態機械（Processed → Held の降格はしない）、
/// バックグラウンドの追いつきスキャン契約、古い受信箱行の purge を対象とする。
/// </summary>
public sealed class ImportPipelinePhase19Tests
{
    [Theory]
    [InlineData("notes.pdf", true)]
    [InlineData("notes.DOCX", true)]
    [InlineData("photo.PNG", true)]
    [InlineData("archive.zip", true)]
    [InlineData("script.ps1", true)]
    public void IsSupportedDocument_AcceptsKnownDocumentExtensions(string name, bool expected)
        => Assert.Equal(expected, FileTypeDetector.IsSupportedDocument(Path.Combine("C:\\docs", name)));

    [Theory]
    [InlineData("data.xyz")]
    [InlineData("tool.exe")]
    [InlineData("mystery")]
    [InlineData("partial.tmp")]
    [InlineData("download.part")]
    [InlineData("~$locked.docx")]
    [InlineData("chrome.crdownload")]
    public void IsSupportedDocument_RejectsUnknownAndTemporaryFiles(string name)
        => Assert.False(FileTypeDetector.IsSupportedDocument(Path.Combine("C:\\docs", name)));

    [Fact]
    public void IsTemporaryFile_DetectsOfficeLockFilesAndPartialDownloads()
    {
        Assert.True(FileTypeDetector.IsTemporaryFile("C:\\docs\\~$report.docx"));
        Assert.True(FileTypeDetector.IsTemporaryFile("C:\\docs\\big.tmp"));
        Assert.False(FileTypeDetector.IsTemporaryFile("C:\\docs\\report.docx"));
    }

    [Theory]
    [InlineData(ImportInboxState.Pending, ImportInboxState.Processed, true)]
    [InlineData(ImportInboxState.Pending, ImportInboxState.Held, true)]
    [InlineData(ImportInboxState.Pending, ImportInboxState.Failed, true)]
    [InlineData(ImportInboxState.Failed, ImportInboxState.Processed, true)]
    [InlineData(ImportInboxState.Failed, ImportInboxState.Pending, true)]
    [InlineData(ImportInboxState.Held, ImportInboxState.Processed, true)]
    [InlineData(ImportInboxState.Held, ImportInboxState.Pending, true)]
    [InlineData(ImportInboxState.Held, ImportInboxState.Failed, true)]
    [InlineData(ImportInboxState.Processed, ImportInboxState.Held, false)]
    [InlineData(ImportInboxState.Processed, ImportInboxState.Failed, false)]
    [InlineData(ImportInboxState.Processed, ImportInboxState.Pending, false)]
    [InlineData(ImportInboxState.Pending, ImportInboxState.Pending, true)]
    [InlineData(ImportInboxState.Pending, ImportInboxState.MissingMetadata, true)]
    [InlineData(ImportInboxState.Pending, ImportInboxState.Ambiguous, true)]
    [InlineData(ImportInboxState.MissingMetadata, ImportInboxState.Processed, true)]
    [InlineData(ImportInboxState.MissingMetadata, ImportInboxState.Pending, true)]
    [InlineData(ImportInboxState.MissingMetadata, ImportInboxState.Held, true)]
    [InlineData(ImportInboxState.MissingMetadata, ImportInboxState.Failed, true)]
    [InlineData(ImportInboxState.MissingMetadata, ImportInboxState.Ambiguous, false)]
    [InlineData(ImportInboxState.MissingMetadata, ImportInboxState.MissingMetadata, true)]
    [InlineData(ImportInboxState.Ambiguous, ImportInboxState.Processed, true)]
    [InlineData(ImportInboxState.Ambiguous, ImportInboxState.Pending, true)]
    [InlineData(ImportInboxState.Ambiguous, ImportInboxState.Held, true)]
    [InlineData(ImportInboxState.Ambiguous, ImportInboxState.Failed, true)]
    [InlineData(ImportInboxState.Ambiguous, ImportInboxState.Ambiguous, true)]
    [InlineData(ImportInboxState.Ambiguous, ImportInboxState.MissingMetadata, false)]
    public void StateMachine_AllowsOnlyPermittedTransitions(
        ImportInboxState from, ImportInboxState to, bool expected)
        => Assert.Equal(expected, ImportInboxStateMachine.CanTransition(from, to));

    [Fact]
    public void IsBackgroundScanner_ImplementedByWatcher()
    {
        // 本番の watcher はバックグラウンド追いつきスキャンを利用する。
        // ポータルインターフェースはクラスと同じ Services 名前空間にある。
        var watcherType = typeof(StudyDocumentManager.Services.WatchedFolderWatcher);
        Assert.True(typeof(StudyDocumentManager.Services.IBackgroundScanWatcher).IsAssignableFrom(watcherType));
        Assert.NotNull(watcherType.GetMethod(
            "StartScanInBackground", BindingFlags.Public | BindingFlags.Instance));
        Assert.Equal(500, StudyDocumentManager.Services.WatchedFolderWatcher.ScanBatchLimit);
    }

    [Fact]
    public void WatchedFolder_LastScanAt_RaisesPropertyChanged()
    {
        var folder = new WatchedFolder();
        var changed = new List<string?>();
        folder.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        folder.LastScanAt = DateTime.Now;

        Assert.Contains(nameof(WatchedFolder.LastScanAt), changed);
    }
}

public sealed class ImportInboxModelLifecycleTests : IDisposable
{
    private readonly string _source = Path.Combine(Path.GetTempPath(), $"phase19-{Guid.NewGuid():N}.pdf");
    private readonly InMemoryInbox _inbox = new();

    public ImportInboxModelLifecycleTests() => File.WriteAllText(_source, "test");

    public void Dispose()
    {
        try { if (File.Exists(_source)) File.Delete(_source); }
        catch { /* ベストエフォートの後片付け */ }
    }

    [Fact]
    public void Retry_OnProcessedRow_IsRefusedAndStateStaysProcessed()
    {
        var item = new ImportInboxItem { Id = 1, SourcePath = _source, DisplayName = "done", State = ImportInboxState.Processed };
        _inbox.Items.Add(item);
        var model = new StudyDocumentManager.Models.ImportInboxModel(
            _inbox, new NoopLauncher(), new NoopNav(), new KeyLocalizationService(), new ImportedStub())
        { SelectedItem = item };

        model.RetrySelectedCommand.Execute(null);

        Assert.Equal(ImportInboxState.Processed, item.State);
        Assert.Equal("Msg_Error", model.ErrorMessage);
    }

    [Fact]
    public void ResolveHeld_MovesHeldRowToProcessed_AndIsDisabledElsewhere()
    {
        var item = new ImportInboxItem { Id = 1, SourcePath = _source, DisplayName = "dup", State = ImportInboxState.Held };
        _inbox.Items.Add(item);
        var model = new StudyDocumentManager.Models.ImportInboxModel(
            _inbox, new NoopLauncher(), new NoopNav(), new KeyLocalizationService())
        { SelectedItem = item };

        Assert.True(model.CanResolveHeld);
        model.ResolveHeldCommand.Execute(null);

        Assert.Equal(ImportInboxState.Processed, _inbox.GetById(1)!.State);
        Assert.False(model.CanResolveHeld);
    }

    private sealed class InMemoryInbox : IImportInboxRepository
    {
        public List<ImportInboxItem> Items { get; } = new();
        public IReadOnlyList<ImportInboxItem> GetAll(bool includeProcessed = false)
            => includeProcessed ? Items : Items.Where(i => i.State != ImportInboxState.Processed).ToList();
        public ImportInboxItem? GetById(int id) => Items.FirstOrDefault(i => i.Id == id);
        public int Add(ImportInboxItem item) { item.Id = Items.Count + 1; Items.Add(item); return item.Id; }
        public bool Update(ImportInboxItem item) => true;
        public bool UpdateState(int id, ImportInboxState state, string? failureCode = null, ImportInboxState? expectedState = null)
        {
            var current = GetById(id);
            if (current is null || !ImportInboxStateMachine.CanTransition(current.State, state))
                return false;
            current.State = state;
            current.FailureCode = failureCode;
            return true;
        }
        public int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes) => 0;
    }

    private sealed class ImportedStub : IDroppedFileImportService
    {
        public List<string> GetAvailableSubjects(IReadOnlyList<string> fallbackSubjects) => [];
        public List<string> GetAvailableTypes(IReadOnlyList<string> fallbackTypes) => [];
        public DocumentImportOutcome SaveDocument(StudyDocument document) => DocumentImportOutcome.Imported;
        public StudyDocument BuildDocumentFromPath(string path) => new() { Name = "x", FilePath = path };
    }

    private sealed class NoopLauncher : IProcessLauncherService
    {
        public void OpenFile(string p) { }
        public void RevealInExplorer(string p) { }
        public void OpenUrl(string u) { }
    }

    private sealed class NoopNav : INavigationService
    {
        public bool CanGoBack => true;
        public void NavigateTo(string v) { }
        public void NavigateTo(string v, object? p) { }
        public void GoBack() { }
    }
}

public sealed class ImportInboxStateMachineTests : DatabaseTestBase
{
    private readonly ImportInboxRepository _inbox;

    public ImportInboxStateMachineTests() => _inbox = new ImportInboxRepository(Db);

    private int Seed(ImportInboxState state)
        => _inbox.Add(new ImportInboxItem
        {
            SourcePath = $"C:\\docs\\{Guid.NewGuid():N}.pdf",
            DisplayName = "doc",
            State = state
        });

    [Fact]
    public void UpdateState_RejectsProcessedDemotion_AndKeepsRowUntouched()
    {
        var id = Seed(ImportInboxState.Pending);
        Assert.True(_inbox.UpdateState(id, ImportInboxState.Processed));

        Assert.False(_inbox.UpdateState(id, ImportInboxState.Held));
        Assert.Equal(ImportInboxState.Processed, _inbox.GetById(id)!.State);
    }

    [Fact]
    public void UpdateState_AllowsHeldToProcessed_SoTheUserCanResolveDuplicates()
    {
        var id = Seed(ImportInboxState.Held);

        Assert.True(_inbox.UpdateState(id, ImportInboxState.Processed));
        Assert.Equal(ImportInboxState.Processed, _inbox.GetById(id)!.State);
    }

    [Fact]
    public void UpdateState_UnknownRow_ReturnsFalse()
        => Assert.False(_inbox.UpdateState(9999, ImportInboxState.Processed));

    [Fact]
    public void PurgeOldRows_RemovesOnlyStaleSettledRows_AndKeepsRecentAndPending()
    {
        // created_at/updated_at は既定で現在時刻になるため、直接 SQL で行を古くする。
        var staleHeld = Seed(ImportInboxState.Held);
        var staleFailed = Seed(ImportInboxState.Failed);
        var freshHeld = Seed(ImportInboxState.Held);
        var pending = Seed(ImportInboxState.Pending);

        AgeRows([staleHeld, staleFailed, pending], DateTime.Now.AddDays(-40));

        var removed = _inbox.PurgeOldRows(TimeSpan.FromDays(30));

        Assert.Equal(2, removed);
        Assert.Null(_inbox.GetById(staleHeld));
        Assert.Null(_inbox.GetById(staleFailed));
        Assert.NotNull(_inbox.GetById(freshHeld));
        // Pending は未解決の作業なので自動削除しない。
        Assert.NotNull(_inbox.GetById(pending));
    }

    [Fact]
    public void PurgeOldRows_KeepsProcessedRows_SoTheCatchUpScanDoesNotReAddThem()
    {
        var staleProcessed = Seed(ImportInboxState.Processed);
        AgeRows([staleProcessed], DateTime.Now.AddDays(-40));

        var removed = _inbox.PurgeOldRows(TimeSpan.FromDays(30));

        Assert.Equal(0, removed);
        Assert.NotNull(_inbox.GetById(staleProcessed));
    }

    [Theory]
    [InlineData("th-TH")]
    [InlineData("ar-SA")]
    public void PurgeOldRows_UsesInvariantDateText_UnderNonGregorianCulture(string cultureName)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            // カレンダーを明示的に固定する。ICU が一部の環境でこれらのカルチャを
            // Gregorian に割り当てるとバグが隠れるため。
            var culture = (CultureInfo)CultureInfo.GetCultureInfo(cultureName).Clone();
            culture.DateTimeFormat.Calendar = cultureName == "th-TH"
                ? new ThaiBuddhistCalendar()
                : new UmAlQuraCalendar();
            CultureInfo.CurrentCulture = culture;
            var fresh = Seed(ImportInboxState.Held);
            var stale = Seed(ImportInboxState.Held);
            AgeRows([stale], DateTime.Now.AddDays(-40));

            var removed = _inbox.PurgeOldRows(TimeSpan.FromDays(30));

            Assert.Equal(1, removed);
            Assert.NotNull(_inbox.GetById(fresh));
            Assert.Null(_inbox.GetById(stale));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void UpdateState_RejectsDemotionWhenRowWasProcessedAfterTheCallerLoadedIt()
    {
        var id = Seed(ImportInboxState.Held);

        // 呼び出し側の読み取りと書き込みの間に、別インスタンスが行を完了させる状況を模す。
        // 古い Held -> Held / Held -> Failed の書き込みが、新しい Processed 状態を
        // 上書きしてはならない。
        Assert.True(_inbox.UpdateState(id, ImportInboxState.Processed));
        Assert.False(_inbox.UpdateState(id, ImportInboxState.Failed));
        Assert.Equal(ImportInboxState.Processed, _inbox.GetById(id)!.State);
    }

    private void AgeRows(IEnumerable<int> ids, DateTime timestamp)
    {
        using var conn = Db.OpenConnection();
        foreach (var id in ids)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE import_inbox SET updated_at=@ts WHERE id=@id";
            cmd.Parameters.AddWithValue("@ts", timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        }
    }
}

public sealed class ImportInboxReimportTests : DatabaseTestBase
{
    [Fact]
    public async Task BatchImport_ReimportOfProcessedSource_PreservesProcessedRowAndDocumentLink()
    {
        Db.InsertDocument(new StudyDocument { Name = "Imported", FilePath = "same.pdf", Subject = "S", Type = "T" });
        var documentId = Repo.GetAll().Single().Id;
        var inbox = new ImportInboxRepository(Db);
        var id = inbox.Add(new ImportInboxItem
        {
            SourcePath = "same.pdf",
            DisplayName = "Imported",
            State = ImportInboxState.Processed,
            DocumentId = documentId
        });
        var model = new StudyDocumentManager.Models.BatchImportModel(
            new RecordingDialogService(),
            new StubFileDialogService(),
            new StubNavigationService(),
            new KeyLocalizationService(),
            new StudyDocumentManager.Services.DroppedFileImportService(Repo),
            inbox);
        model.DefaultSubject = "Physics";
        model.Files.Add(new FileImportItem { FileName = "same", FilePath = "same.pdf", FileType = "PDF", IsSelected = true });

        await model.ImportCommand.ExecuteAsync(null);

        var row = inbox.GetById(id)!;
        Assert.Equal(ImportInboxState.Processed, row.State);
        Assert.Equal(documentId, row.DocumentId);
    }
}

public sealed class ImportInboxStaleModelTests : DatabaseTestBase
{
    private readonly string _source = Path.Combine(Path.GetTempPath(), $"phase19-stale-{Guid.NewGuid():N}.pdf");

    public ImportInboxStaleModelTests() => File.WriteAllText(_source, "test");

    [Fact]
    public void Retry_OnStaleModelRow_DoesNotDemoteConcurrentProcessedRow()
    {
        try
        {
            var repository = new ImportInboxRepository(Db);
            var id = repository.Add(new ImportInboxItem
            {
                SourcePath = _source,
                DisplayName = "stale",
                State = ImportInboxState.Failed
            });
            var model = new StudyDocumentManager.Models.ImportInboxModel(
                repository, new NoopLauncher(), new NoopNav(), new KeyLocalizationService(), new DuplicateImportService())
            { SelectedItem = repository.GetById(id) };

            // このモデルが古い Failed スナップショットを保持している間に、
            // 別インスタンスが行を解決する。
            Assert.True(repository.UpdateState(id, ImportInboxState.Processed));

            model.RetrySelectedCommand.Execute(null);

            var row = repository.GetById(id)!;
            Assert.Equal(ImportInboxState.Processed, row.State);
        }
        finally
        {
            try { if (File.Exists(_source)) File.Delete(_source); }
            catch { /* ベストエフォートの後片付け */ }
        }
    }

    private sealed class DuplicateImportService : IDroppedFileImportService
    {
        public List<string> GetAvailableSubjects(IReadOnlyList<string> fallbackSubjects) => [];
        public List<string> GetAvailableTypes(IReadOnlyList<string> fallbackTypes) => [];
        public DocumentImportOutcome SaveDocument(StudyDocument document) => DocumentImportOutcome.SkippedDuplicate;
        public StudyDocument BuildDocumentFromPath(string path) => new() { Name = "x", FilePath = path };
    }

    private sealed class NoopLauncher : IProcessLauncherService
    {
        public void OpenFile(string p) { }
        public void RevealInExplorer(string p) { }
        public void OpenUrl(string u) { }
    }

    private sealed class NoopNav : INavigationService
    {
        public bool CanGoBack => true;
        public void NavigateTo(string v) { }
        public void NavigateTo(string v, object? p) { }
        public void GoBack() { }
    }
}
