using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Dashboard の5つの振る舞い修正の証明テスト。
/// 1: フィルター中は統計カードが絞り込み結果に連動する（Category は絞り込み内の distinct subject 数）
/// 2: Refresh は検索キーワードと詳細フィルターを保持する
/// 3: バックアップのキャンセル/エラー後は数秒でバナーが自動で閉じる
/// 4: 重要フラグの切替は LoadData せず現在の行を直接更新する
/// 5: クリップボード失敗時に例外メッセージをそのまま表示しない
/// </summary>
public sealed class DashboardBehaviorFixTests : DatabaseTestBase
{
    private DashboardModel CreateModel(IDocumentRepository? repo = null)
        => new(
            repo ?? new DocumentRepository(Db),
            new DocumentRepository(Db),
            new CategoryRepository(Db),
            new CollectionRepository(Db),
            new RecentFileRepository(Db),
            new RecordingDialogService(),
            new StubFileDialogService(),
            new StubCustomDialog(),
            new StubNavigationService(),
            new StubClipboardService(),
            new StubProcessLauncherService(),
            new StubExport(),
            new StubBackup(),
            new StubLocalizationService());

    private StudyDocument Seed(string name, string subject = "Math", bool important = false,
        DateTime? deadline = null, string? filePath = null)
    {
        filePath ??= $@"C:\docs\{Guid.NewGuid():N}.pdf";
        Assert.True(Repo.Add(new StudyDocument
        {
            Name = name,
            Subject = subject,
            Type = "PDF",
            FilePath = filePath,
            Deadline = deadline,
            IsImportant = important
        }));
        return Repo.GetAll().Single(d => d.Name == name);
    }

    // ── Fix 1: フィルター中の統計カード ──

    [Fact]
    public void Stats_WhenFiltered_CountCurrentResultSet_NotWholeDb()
    {
        Seed("Math important overdue", "Math", important: true, deadline: DateTime.Today.AddDays(-3), filePath: "");
        Seed("Math plain", "Math");
        Seed("Physics doc", "Physics");

        var model = CreateModel();
        model.Initialize();

        Assert.Equal(3, model.TotalCount);
        Assert.Equal(1, model.ImportantCount);
        Assert.Equal(1, model.OverdueCount);
        Assert.Equal(1, model.NoFileCount);

        model.SearchKeyword = "Math";
        model.SearchCommand.Execute(null);

        Assert.Equal(2, model.Documents.Count);
        Assert.Equal(2, model.TotalCount);
        Assert.Equal(1, model.ImportantCount);
        Assert.Equal(1, model.OverdueCount);
        Assert.Equal(1, model.NoFileCount);
        // Category カードは絞り込み結果に含まれる subject の種類数（カタログ全体ではない）
        Assert.Equal(1, model.SubjectCount);
    }

    [Fact]
    public void Stats_Overdue_MatchesBetweenLoadAndFilterPaths()
    {
        // date(deadline) < date('now','localtime') と同じ「日付のみ」比較で両経路が一致すること
        Seed("Overdue yesterday", deadline: DateTime.Today.AddDays(-1));
        Seed("Due today", deadline: DateTime.Today);
        Seed("Future", deadline: DateTime.Today.AddDays(5));

        var model = CreateModel();
        model.Initialize();
        // LoadData 経路: 今日が期限のものは含まれない
        Assert.Equal(1, model.OverdueCount);

        model.SearchKeyword = "a"; // 全件にマッチするキーワードでフィルター経路へ
        model.SearchCommand.Execute(null);

        Assert.Equal(3, model.Documents.Count);
        Assert.Equal(1, model.OverdueCount);
    }

    // ── Fix 2: Refresh は検索条件を保持する ──

    [Fact]
    public void Refresh_KeepsSearchKeywordAndAdvancedFilterPanel()
    {
        Seed("Alpha math");
        Seed("Beta physics", "Physics");

        var model = CreateModel();
        model.Initialize();

        model.SearchKeyword = "math";
        model.IsAdvancedFilterVisible = true;
        model.SelectedSubject = "Math";
        model.SearchCommand.Execute(null);

        Assert.Single(model.Documents);

        model.RefreshCommand.Execute(null);

        Assert.Equal("math", model.SearchKeyword);
        Assert.True(model.IsAdvancedFilterVisible);
        Assert.Equal("Math", model.SelectedSubject);
        // フィルターが保持されるので再適用後も 1 件のまま
        Assert.Single(model.Documents);
        Assert.Equal(1, model.TotalCount);
    }

    [Fact]
    public void Refresh_WithoutFilters_ReloadsAll()
    {
        Seed("One");
        Seed("Two", "Physics");

        var model = CreateModel();
        model.Initialize();
        Assert.Equal(2, model.Documents.Count);

        model.RefreshCommand.Execute(null);

        Assert.Equal(string.Empty, model.SearchKeyword);
        Assert.False(model.IsAdvancedFilterVisible);
        Assert.Equal(2, model.Documents.Count);
        Assert.Equal(2, model.TotalCount);
    }

    // ── Fix 4: 重要フラグ切替は LoadData しない ──

    [Fact]
    public void ToggleImportantInline_UpdatesItemWithoutFullReload()
    {
        var doc = Seed("Star me", important: false);
        var countingRepo = new CountingDocumentRepository(Repo);
        var model = CreateModel(countingRepo);
        model.Initialize();
        var listed = model.Documents.Single(d => d.Id == doc.Id);
        int getAllAfterInit = countingRepo.GetAllCount;

        model.ToggleImportantInlineCommand.Execute(listed);

        Assert.True(listed.IsImportant);
        Assert.Single(countingRepo.Updated);
        // LoadData（GetAll 再取得）が呼ばれていないこと
        Assert.Equal(getAllAfterInit, countingRepo.GetAllCount);
        // 統計カードは現在の表示に合わせて更新される
        Assert.Equal(1, model.ImportantCount);
    }

    [Fact]
    public async Task ToggleImportant_UpdatesStatsWithoutFullReload()
    {
        var doc = Seed("Star via command", important: false);
        var countingRepo = new CountingDocumentRepository(Repo);
        var model = CreateModel(countingRepo);
        model.Initialize();
        model.SelectedDocument = model.Documents.Single(d => d.Id == doc.Id);
        int getAllAfterInit = countingRepo.GetAllCount;

        await model.ToggleImportantCommand.ExecuteAsync(null);

        Assert.True(model.SelectedDocument.IsImportant);
        Assert.Equal(getAllAfterInit, countingRepo.GetAllCount);
        Assert.Equal(1, model.ImportantCount);
    }

    // ── Fix 3: キャンセル後にバナーが自動で閉じる ──

    [Fact]
    public async Task BackupCancel_AutoHidesStripAfterDelay()
    {
        var backup = new GatedBackupService { BackupResult = (true, "b.db", null) };
        var model = new DashboardModel(
            null!, null!, null!, null!, null!,
            new RecordingDialogService(), null!, null!, null!, null!, null!, null!,
            backup, new StubLocalizationService());

        var operation = model.BackupDatabaseCommand.ExecuteAsync(null);
        await backup.Started.Task;

        model.CancelBackupCommand.Execute(null);
        backup.Release();
        await operation;

        Assert.True(model.BackupCancelled);
        Assert.True(model.IsBackupOperationVisible);

        Assert.True(await WaitForAsync(() => !model.IsBackupOperationVisible, TimeSpan.FromSeconds(10)),
            "backup strip did not auto-hide after cancel");
        Assert.False(model.BackupCancelled);
    }

    [Fact]
    public async Task BackupError_AutoHidesStripAfterDelay()
    {
        var backup = new GatedBackupService { BackupResult = (false, null, "disk full") };
        var model = new DashboardModel(
            null!, null!, null!, null!, null!,
            new RecordingDialogService(), null!, null!, null!, null!, null!, null!,
            backup, new StubLocalizationService());

        var operation = model.BackupDatabaseCommand.ExecuteAsync(null);
        await backup.Started.Task;
        backup.Release();
        await operation;

        Assert.False(string.IsNullOrEmpty(model.BackupError));
        Assert.True(model.IsBackupOperationVisible);

        Assert.True(await WaitForAsync(() => !model.IsBackupOperationVisible, TimeSpan.FromSeconds(10)),
            "backup strip did not auto-hide after error");
    }

    [Fact]
    public async Task BackupSuccess_DoesNotShowCancelledStrip()
    {
        var backup = new GatedBackupService { BackupResult = (true, "b.db", null) };
        var model = new DashboardModel(
            null!, null!, null!, null!, null!,
            new RecordingDialogService(), null!, null!, null!, null!, null!, null!,
            backup, new StubLocalizationService());

        var operation = model.BackupDatabaseCommand.ExecuteAsync(null);
        await backup.Started.Task;
        backup.Release();
        await operation;

        Assert.False(model.IsBackupOperationVisible);
        Assert.Equal(100, model.BackupProgress);
    }

    // ── Fix 5: クリップボード失敗で例外メッセージを露出しない ──

    [Fact]
    public async Task CopyPath_ClipboardFailure_ShowsLocalizedErrorNotExceptionMessage()
    {
        var doc = Seed("Copy target", filePath: Path.Combine(Path.GetTempPath(), $"sdm_{Guid.NewGuid():N}.pdf"));
        var dialog = new RecordingDialogService();
        var model = new DashboardModel(
            new DocumentRepository(Db), new DocumentRepository(Db), new CategoryRepository(Db),
            new CollectionRepository(Db), new RecentFileRepository(Db), dialog,
            new StubFileDialogService(), new StubCustomDialog(), new StubNavigationService(),
            new ThrowingClipboard(), new StubProcessLauncherService(), new StubExport(),
            new StubBackup(), new StubLocalizationService())
        {
            SelectedDocument = doc
        };

        await model.CopyPathCommand.ExecuteAsync(null);

        var error = Assert.Single(dialog.Timeline, t => t.StartsWith("error|"));
        // StubLocalizationService はキーをそのまま返すので Msg_Error キー名が入る
        Assert.Contains("Msg_Error", error);
        Assert.DoesNotContain("clipboard unavailable", error);
    }

    [Fact]
    public async Task OpenFolder_ProcessLauncherFailure_ShowsLocalizedErrorNotExceptionMessage()
    {
        var doc = Seed("Folder target", filePath: Path.Combine(Path.GetTempPath(), $"sdm_{Guid.NewGuid():N}.pdf"));
        var dialog = new RecordingDialogService();
        var model = new DashboardModel(
            new DocumentRepository(Db), new DocumentRepository(Db), new CategoryRepository(Db),
            new CollectionRepository(Db), new RecentFileRepository(Db), dialog,
            new StubFileDialogService(), new StubCustomDialog(), new StubNavigationService(),
            new StubClipboardService(), new ThrowingLauncher(), new StubExport(),
            new StubBackup(), new StubLocalizationService())
        {
            SelectedDocument = doc
        };

        await model.OpenFolderCommand.ExecuteAsync(null);

        var error = Assert.Single(dialog.Timeline, t => t.StartsWith("error|"));
        Assert.Contains("Msg_Error", error);
        Assert.DoesNotContain("reveal failed", error);
    }

    // ── helpers ──

    private static async Task<bool> WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(50);
        }
        return condition();
    }

    private sealed class CountingDocumentRepository(IDocumentRepository inner) : IDocumentRepository
    {
        public int GetAllCount { get; private set; }
        public List<StudyDocument> Updated { get; } = [];

        public List<StudyDocument> GetAll() { GetAllCount++; return inner.GetAll(); }
        public StudyDocument? GetById(int id) => inner.GetById(id);
        public List<StudyDocument> Search(string keyword) => inner.Search(keyword);
        public List<StudyDocument> Filter(string subject, string type) => inner.Filter(subject, type);
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant)
            => inner.SearchAdvanced(keyword, subject, type, fromDate, toDate, minSize, maxSize, isImportant);
        public List<StudyDocument> SearchAdvancedWithNotes(string? keyword, string? subject, string? type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant)
            => inner.SearchAdvancedWithNotes(keyword, subject, type, fromDate, toDate, minSize, maxSize, isImportant);
        public List<StudyDocument> SearchAdvancedWithStatus(string? keyword, string? subject, string? type, DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant, string? status)
            => inner.SearchAdvancedWithStatus(keyword, subject, type, fromDate, toDate, minSize, maxSize, isImportant, status);
        public bool Add(StudyDocument document) => inner.Add(document);
        public bool AddWithCatalogs(StudyDocument document) => inner.AddWithCatalogs(document);
        public bool Update(StudyDocument document) { Updated.Add(document); return inner.Update(document); }
        public bool Delete(int id) => inner.Delete(id);
        public List<string> GetDistinctSubjects() => inner.GetDistinctSubjects();
        public List<string> GetDistinctTypes() => inner.GetDistinctTypes();
        public List<string> GetDistinctTags() => inner.GetDistinctTags();
        public List<StudyDocument> GetUpcomingDeadlines(int days) => inner.GetUpcomingDeadlines(days);
        public List<StudyDocument> GetOverdueDocuments() => inner.GetOverdueDocuments();
        public List<StudyDocument> GetUncategorizedDocuments() => inner.GetUncategorizedDocuments();
        public List<StudyDocument> GetDocumentsWithMissingMetadata() => inner.GetDocumentsWithMissingMetadata();
        public void EnsureSubjectExists(string subject) => inner.EnsureSubjectExists(subject);
        public void EnsureTypeExists(string type) => inner.EnsureTypeExists(type);
    }

    private sealed class GatedBackupService : IBackupService
    {
        public (bool Success, string? Path, string? Error) BackupResult { get; set; }
        public TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<(bool Success, string? Path, string? Error)> BackupAsync(CancellationToken cancellationToken)
        {
            Started.TrySetResult(true);
            await _release.Task.WaitAsync(cancellationToken);
            return BackupResult;
        }

        public Task<(bool Success, string? Path, string? Error)> BackupAsync()
            => Task.FromResult(BackupResult);

        public Task<(bool Success, string? Error)> RestoreAsync(CancellationToken cancellationToken)
            => Task.FromResult((true, (string?)null));

        public Task<(bool Success, string? Error)> RestoreAsync()
            => Task.FromResult((true, (string?)null));

        public void Release() => _release.TrySetResult(true);
    }

    private sealed class ThrowingClipboard : IClipboardService
    {
        public Task SetTextAsync(string text) => throw new InvalidOperationException("clipboard unavailable");
    }

    private sealed class ThrowingLauncher : IProcessLauncherService
    {
        public void OpenFile(string filePath) { }
        public void OpenFolder(string folderPath) { }
        public void RevealInExplorer(string filePath) => throw new IOException("reveal failed");
        public void OpenUrl(string url) { }
    }

    private sealed class StubCustomDialog : ICustomDialogService
    {
        public Task<string?> ShowOpenFileAsync(string title, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowOpenFolderAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> ShowSaveFileAsync(string title, string defaultFileName, string? filter = null) => Task.FromResult<string?>(null);
        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory) => Task.FromResult<string?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(string documentName, IList<(int Id, string Name, int DocCount)> collections) => Task.FromResult((-1, (string?)null));
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(string collectionName, IEnumerable<StudyDocument> allDocuments, IEnumerable<int> alreadyInCollection) => Task.FromResult<List<StudyDocument>?>(null);
        public Task<Core.DTOs.AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types) => Task.FromResult<Core.DTOs.AddDocumentDraft?>(null);
    }

    private sealed class StubExport : IExportService
    {
        public Task<ExportResult> ExportCsvAsync(IReadOnlyList<StudyDocument> documents, string? suggestedFileName)
            => Task.FromResult(new ExportResult(true));
    }

    private sealed class StubBackup : IBackupService
    {
        public Task<(bool Success, string? Path, string? Error)> BackupAsync() => Task.FromResult((true, (string?)null, (string?)null));
        public Task<(bool Success, string? Error)> RestoreAsync() => Task.FromResult((true, (string?)null));
    }

    [Fact]
    public void ToggleImportantInline_ReassignsDocuments_ToRefreshStarBinding()
    {
        Seed("a.pdf");
        var model = CreateModel();
        model.Initialize();
        var before = model.Documents;
        model.ToggleImportantInlineCommand.Execute(model.Documents[0]);
        Assert.True(model.Documents[0].IsImportant);
        Assert.NotSame(before, model.Documents); // 再代入されてバインディングが更新されること
    }
}
