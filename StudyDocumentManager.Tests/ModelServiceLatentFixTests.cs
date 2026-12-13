using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.DTOs;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Services/Models 監査の潜在修正（イベント購読リーク、ダイアログ多重表示、
/// 言語フォールバック、ウォッチャ重複通知、コレクション件数の N+1）の回帰テスト。
/// </summary>
public sealed class ModelServiceLatentFixTests
{
    // ─── 監査 finding 1: LocalizationService へのイベント購読リーク ───

    [Fact]
    public void DuplicateDetectionModel_Dispose_UnsubscribesLanguageChanged()
    {
        var loc = new CountingLocalizationService();
        var model = new DuplicateDetectionModel(null!, null!, loc, new StubDuplicateReviewService());

        Assert.Equal(1, loc.SubscriberCount);
        model.Dispose();
        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void FileIntegrityCheckModel_Dispose_UnsubscribesLanguageChanged()
    {
        var loc = new CountingLocalizationService();
        var model = new FileIntegrityCheckModel(null!, null, null!, null!, loc);

        Assert.Equal(1, loc.SubscriberCount);
        model.Dispose();
        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void RecentFilesModel_Dispose_UnsubscribesLanguageChanged()
    {
        var loc = new CountingLocalizationService();
        var model = new RecentFilesModel(null!, null!, new EmptyRecentFileRepository(), null!, loc);

        Assert.Equal(1, loc.SubscriberCount);
        model.Dispose();
        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void RelatedDocumentsModel_Dispose_UnsubscribesLanguageChanged()
    {
        var loc = new CountingLocalizationService();
        var model = new RelatedDocumentsModel(null!, null!, null!, null!, loc);

        Assert.Equal(1, loc.SubscriberCount);
        model.Dispose();
        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void SmartViewsModel_Dispose_UnsubscribesLanguageChanged()
    {
        var loc = new CountingLocalizationService();
        var model = new SmartViewsModel(new EmptySavedSearchRepository(), new EmptyCategoryRepository(), null!, null!, loc);

        Assert.Equal(1, loc.SubscriberCount);
        model.Dispose();
        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void ReportModel_Dispose_UnsubscribesLanguageChanged()
    {
        var loc = new CountingLocalizationService();
        var model = new ReportModel(new EmptyReportRepository(), null, loc);

        // Report は view の attach 時に購読する。
        model.AttachLocalization();
        Assert.Equal(1, loc.SubscriberCount);
        model.Dispose();
        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void AddEditModel_Dispose_UnsubscribesLanguageChanged()
    {
        var loc = new CountingLocalizationService();
        var model = new AddEditModel(null!, new EmptyCategoryRepository(), null!, null!, null!, loc);

        Assert.Equal(1, loc.SubscriberCount);
        model.Dispose();
        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void Dispose_IsSafeToCallMultipleTimes()
    {
        var loc = new CountingLocalizationService();
        var model = new DuplicateDetectionModel(null!, null!, loc, new StubDuplicateReviewService());

        model.Dispose();
        model.Dispose();
        model.Dispose();

        Assert.Equal(0, loc.SubscriberCount);
    }

    [Fact]
    public void NavigationService_RepeatedNavigation_DoesNotGrowLanguageChangedSubscribers()
    {
        var loc = new CountingLocalizationService();
        var provider = new TransientModelProvider(loc);
        var main = new MainWindowModel(
            provider.CreateDashboard(),
            new StubNavigationService(),
            new NullDialogService(),
            new NullCustomDialogService(),
            new NullDroppedFileImportService(),
            new NullLifecycleService(),
            loc,
            new InMemorySettingsService(),
            new NullUpdateService());

        var nav = new NavigationService(provider);
        nav.SetMainModel(main);
        var baseline = loc.SubscriberCount;
        Assert.True(baseline >= 2, $"baseline subscribers: {baseline}");

        for (var i = 0; i < 10; i++)
        {
            nav.NavigateTo("duplicates");
            Assert.Equal(baseline, loc.SubscriberCount);

            nav.NavigateTo("dashboard");
            Assert.Equal(baseline, loc.SubscriberCount);
        }
    }

    // ─── 監査 finding 3: update-check の例外握りつぶし ───

    [Fact]
    public async Task MainWindowModel_UpdateCheckFailure_IsLoggedNotSilentlySwallowed()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sdm_update_log_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            CrashLogger.SetLogDirectory(directory);
            var loc = new CountingLocalizationService();
            _ = new MainWindowModel(
                CreateDashboard(loc),
                new StubNavigationService(),
                new NullDialogService(),
                new NullCustomDialogService(),
                new NullDroppedFileImportService(),
                new NullLifecycleService(),
                loc,
                new InMemorySettingsService(),
                new ThrowingUpdateService());

            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline && !LogContains("update-check"))
                await Task.Delay(200);

            Assert.True(LogContains("update-check"), "update-check failure was not logged.");
            Assert.Contains("update-boom", File.ReadAllText(CrashLogger.LogPath));

            bool LogContains(string marker)
                => File.Exists(CrashLogger.LogPath) && File.ReadAllText(CrashLogger.LogPath).Contains(marker);
        }
        finally
        {
            CrashLogger.SetLogDirectory(null);
            try { Directory.Delete(directory, recursive: true); }
            catch { /* best effort */ }
        }
    }

    // ─── 監査 finding 5: DialogService のダイアログ多重表示 ───

    [AvaloniaFact]
    public async Task ShowConfirmAsync_TwoConcurrentCalls_AreSerializedToOneDialogAtATime()
    {
        var app = Application.Current!;
        var lifetimeField = typeof(Application).GetField(
            "_applicationLifetime", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var lifetime = new ClassicDesktopStyleApplicationLifetime();
        var owner = new Window { Width = 200, Height = 120 };
        lifetime.MainWindow = owner;
        lifetimeField.SetValue(app, lifetime);

        try
        {
            owner.Show();
            Dispatcher.UIThread.RunJobs();

            var service = new DialogService(new CountingLocalizationService());
            var first = service.ShowConfirmAsync("First", "first message");
            await WaitUntil(() => owner.OwnedWindows.Count == 1);

            var second = service.ShowConfirmAsync("Second", "second message");
            await Task.Delay(200);
            Dispatcher.UIThread.RunJobs();

            // 2 つ目は 1 つ目が閉じるまで開かない。
            Assert.Single(owner.OwnedWindows);
            Assert.False(second.IsCompleted);

            CloseAllOwned(owner);
            await WaitUntil(() => first.IsCompleted);
            Assert.False(await first);

            // 1 つ目が閉じた後に 2 つ目が開く。
            await WaitUntil(() => owner.OwnedWindows.Count == 1);
            Assert.False(second.IsCompleted);

            CloseAllOwned(owner);
            Assert.False(await second);
            Assert.Empty(owner.OwnedWindows);
        }
        finally
        {
            CloseAllOwned(owner);
            lifetimeField.SetValue(app, null);
            owner.Close();
        }
    }

    private static void CloseAllOwned(Window owner)
    {
        Dispatcher.UIThread.RunJobs();
        foreach (var window in owner.OwnedWindows.ToList())
            window.Close();
    }

    private static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
                return;
            await Task.Delay(50);
        }

        Assert.True(condition(), "condition was not met before timeout.");
    }

    // ─── 監査 finding 4: 言語フォールバックとスレッド安全 ───

    [Fact]
    public void Localization_EnglishSwitch_ResolvesTranslatedValues_AndMissingKeyStaysBracketed()
    {
        var originalCulture = System.Globalization.CultureInfo.CurrentCulture;
        var originalUiCulture = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var loc = new LocalizationService();
            loc.SetLanguage(SupportedLanguage.English);

            Assert.Equal("en", System.Globalization.CultureInfo.CurrentUICulture.Name);
            Assert.Equal("Dashboard", loc["Nav_Dashboard"]);
            Assert.Equal("Save", loc["Action_Save"]);
            Assert.Equal("[Review88_DefinitelyMissingKey]", loc["Review88_DefinitelyMissingKey"]);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = originalCulture;
            System.Globalization.CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Fact]
    public void Localization_SetLanguage_FromTwoThreads_DoesNotThrowAndLeavesConsistentCulture()
    {
        var originalCurrent = System.Globalization.CultureInfo.CurrentCulture;
        var originalUi = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var loc = new LocalizationService();
            var failures = 0;

            Parallel.For(0, 200, index =>
            {
                // SetLanguage は呼び出しスレッドのカルチャも書き換えるため、プールの
                // スレッドを汚さないよう各反復の前後で復元する。
                var iterationCurrent = System.Globalization.CultureInfo.CurrentCulture;
                var iterationUi = System.Globalization.CultureInfo.CurrentUICulture;
                try
                {
                    loc.SetLanguage(index % 2 == 0 ? SupportedLanguage.English : SupportedLanguage.Vietnamese);
                    var value = loc["Nav_Dashboard"];
                    if (string.IsNullOrEmpty(value) || value.StartsWith('['))
                        Interlocked.Increment(ref failures);
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref failures);
                }
                finally
                {
                    System.Globalization.CultureInfo.CurrentCulture = iterationCurrent;
                    System.Globalization.CultureInfo.CurrentUICulture = iterationUi;
                }
            });

            Assert.Equal(0, failures);
            Assert.True(loc.CurrentLanguage is SupportedLanguage.English or SupportedLanguage.Vietnamese);

            // 最後に切り替えた言語で、全キーがその言語の値として解決される。
            // SetLanguage は同一言語への再設定を no-op にするため、必ず別言語から切り替える。
            if (loc.CurrentLanguage != SupportedLanguage.English)
                loc.SetLanguage(SupportedLanguage.English);
            Assert.Equal("Dashboard", loc["Nav_Dashboard"]);
            Assert.Equal(SupportedLanguage.English, loc.CurrentLanguage);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = originalCurrent;
            System.Globalization.CultureInfo.CurrentUICulture = originalUi;
        }
    }

    // ─── 監査 finding 7: 同一パスへの連続通知の重複排除 ───

    [Fact]
    public async Task FileSystemWatcherAdapter_RepeatedWritesWithinWindow_EmitAtMostOncePerPath()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sdm_adapter_dedupe_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            using var adapter = new FileSystemWatcherAdapter(directory, includeSubdirectories: false);
            var seen = new List<DateTime>();
            var gate = new object();
            adapter.FileCreated += (_, _) =>
            {
                lock (gate) seen.Add(DateTime.UtcNow);
            };
            adapter.Start();

            var path = Path.Combine(directory, "burst.txt");
            File.WriteAllText(path, "0");
            for (var i = 1; i <= 4; i++)
            {
                await Task.Delay(80);
                File.AppendAllText(path, i.ToString());
            }

            // OS の通知が遅延する環境でも判定できるよう十分待つ。
            await Task.Delay(700);

            List<DateTime> snapshot;
            lock (gate) snapshot = [.. seen];

            Assert.True(snapshot.Count >= 1, "adapter did not report the file at all.");
            for (var i = 1; i < snapshot.Count; i++)
                Assert.True(snapshot[i] - snapshot[i - 1] >= TimeSpan.FromMilliseconds(400),
                    $"duplicate notification {snapshot[i] - snapshot[i - 1]} apart.");
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch { /* best effort */ }
        }
    }

    // ─── 監査 finding 6: コレクション追加時の件数 N+1 ───

    [Fact]
    public async Task AddToCollection_UsesGroupedCountQuery_WithoutPerCollectionQueries()
    {
        var collectionRepo = new ItemCountCollectionRepository((7, "Math", 3));
        var customDialog = new RecordingCustomDialogService((7, null));
        var model = new DashboardModel(
            new EmptyDocumentRepository(),
            new EmptyRecycleBinRepository(),
            new EmptyCategoryRepository(),
            collectionRepo,
            new EmptyRecentFileRepository(),
            new NullDialogService(),
            null!,
            customDialog,
            null!,
            null!,
            null!,
            null!,
            null!,
            new CountingLocalizationService())
        {
            SelectedDocument = new StudyDocument { Id = 1, Name = "Doc" }
        };

        await model.AddToCollectionCommand.ExecuteAsync(null);

        var item = Assert.Single(customDialog.LastCollections!);
        Assert.Equal(3, item.DocCount);
        // 追加後の Refresh もツリー再構築で件数を引くため、呼び出し回数は固定しない。
        // 不変条件は「コレクションごとの GetDocuments を呼ばない」こと。
        Assert.True(collectionRepo.GetDocumentCountsCalls >= 1);
        Assert.Equal(0, collectionRepo.GetDocumentsCalls);
    }

    [Fact]
    public void Dashboard_CategoryTree_CollectionCounts_UseGroupedQuery()
    {
        var collectionRepo = new ItemCountCollectionRepository((7, "Math", 3), (8, "Science", 5));
        var model = new DashboardModel(
            new EmptyDocumentRepository(),
            new EmptyRecycleBinRepository(),
            new EmptyCategoryRepository(),
            collectionRepo,
            new EmptyRecentFileRepository(),
            new NullDialogService(),
            null!,
            new NullCustomDialogService(),
            null!,
            null!,
            null!,
            null!,
            null!,
            new CountingLocalizationService());

        model.Initialize();

        var collectionItems = model.CategoryTreeItems
            .Where(item => item.FilterType == "collection")
            .ToList();
        Assert.Equal(2, collectionItems.Count);
        Assert.Contains(collectionItems, item => item.Name == "Math" && item.Count == 3);
        Assert.Contains(collectionItems, item => item.Name == "Science" && item.Count == 5);
        Assert.Equal(0, collectionRepo.GetDocumentsCalls);
    }

    private static DashboardModel CreateDashboard(ILocalizationService loc)
        => new(
            new EmptyDocumentRepository(),
            new EmptyRecycleBinRepository(),
            new EmptyCategoryRepository(),
            new EmptyCollectionRepository(),
            new EmptyRecentFileRepository(),
            new NullDialogService(),
            null!,
            new NullCustomDialogService(),
            null!,
            null!,
            null!,
            null!,
            null!,
            loc);

    // ─── テストダブル ────────────────────────────────────────────

    private sealed class CountingLocalizationService : ILocalizationService
    {
        private EventHandler? _languageChanged;
        private SupportedLanguage _current = SupportedLanguage.Japanese;

        public string this[string key] => key;
        public SupportedLanguage CurrentLanguage => _current;
        public int SubscriberCount => _languageChanged?.GetInvocationList().Length ?? 0;
        public IReadOnlyList<SupportedLanguage> AvailableLanguages => Enum.GetValues<SupportedLanguage>();

        public event EventHandler? LanguageChanged
        {
            add => _languageChanged += value;
            remove => _languageChanged -= value;
        }

        public void SetLanguage(SupportedLanguage language)
        {
            _current = language;
            _languageChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>本番 DI (transient) と同じく、解決のたびに新しいモデルを返す。</summary>
    private sealed class TransientModelProvider(ILocalizationService loc) : IServiceProvider
    {
        public DashboardModel CreateDashboard() => new(
            new EmptyDocumentRepository(),
            new EmptyRecycleBinRepository(),
            new EmptyCategoryRepository(),
            new EmptyCollectionRepository(),
            new EmptyRecentFileRepository(),
            new NullDialogService(),
            null!,
            new NullCustomDialogService(),
            null!,
            null!,
            null!,
            null!,
            null!,
            loc);

        public object? GetService(Type serviceType)
            => serviceType == typeof(DashboardModel)
                ? CreateDashboard()
                : serviceType == typeof(DuplicateDetectionModel)
                    ? new DuplicateDetectionModel(null!, null!, loc, new StubDuplicateReviewService())
                    : null;
    }

    private sealed class ThrowingUpdateService : IUpdateService
    {
        public Task<UpdateInfo?> CheckForUpdateAsync()
            => Task.FromException<UpdateInfo?>(new InvalidOperationException("update-boom"));
        public Task CheckSilentlyAsync() => Task.CompletedTask;
        public Task HandleUpdateAsync(UpdateInfo update) => Task.CompletedTask;
    }

    private sealed class NullUpdateService : IUpdateService
    {
        public Task<UpdateInfo?> CheckForUpdateAsync() => Task.FromResult<UpdateInfo?>(null);
        public Task CheckSilentlyAsync() => Task.CompletedTask;
        public Task HandleUpdateAsync(UpdateInfo update) => Task.CompletedTask;
    }

    private sealed class NullDialogService : IDialogService
    {
        public Task ShowMessageAsync(string title, string message) => Task.CompletedTask;
        public Task ShowErrorAsync(string title, string message) => Task.CompletedTask;
        public Task<bool> ShowConfirmAsync(string title, string message) => Task.FromResult(false);
        public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false)
            => Task.FromResult(false);
        public Task<string?> ShowInputAsync(string title, string label, string defaultValue = "", string watermark = "")
            => Task.FromResult<string?>(null);
    }

    private sealed class NullCustomDialogService : ICustomDialogService
    {
        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory)
            => Task.FromResult<string?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(
            string documentName, IList<(int Id, string Name, int DocCount)> collections)
            => Task.FromResult((-1, (string?)null));
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(
            string collectionName, IEnumerable<StudyDocument> allDocuments, IEnumerable<int> alreadyInCollection)
            => Task.FromResult<List<StudyDocument>?>(null);
        public Task<AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types)
            => Task.FromResult<AddDocumentDraft?>(null);
    }

    private sealed class RecordingCustomDialogService((int Id, string? Name) result) : ICustomDialogService
    {
        public IList<(int Id, string Name, int DocCount)>? LastCollections { get; private set; }

        public Task<string?> ShowChangeCategoryAsync(string documentName, IList<string> existingCategories, string currentCategory)
            => Task.FromResult<string?>(null);
        public Task<(int SelectedId, string? NewCollectionName)> ShowSelectCollectionAsync(
            string documentName, IList<(int Id, string Name, int DocCount)> collections)
        {
            LastCollections = collections;
            return Task.FromResult(result);
        }
        public Task<List<StudyDocument>?> ShowDocumentPickerAsync(
            string collectionName, IEnumerable<StudyDocument> allDocuments, IEnumerable<int> alreadyInCollection)
            => Task.FromResult<List<StudyDocument>?>(null);
        public Task<AddDocumentDraft?> ShowAddDocumentAsync(string filePath, IList<string> subjects, IList<string> types)
            => Task.FromResult<AddDocumentDraft?>(null);
    }

    private sealed class NullDroppedFileImportService : IDroppedFileImportService
    {
        public List<string> GetAvailableSubjects(IReadOnlyList<string> fallbackSubjects) => [.. fallbackSubjects];
        public List<string> GetAvailableTypes(IReadOnlyList<string> fallbackTypes) => [.. fallbackTypes];
        public DocumentImportOutcome SaveDocument(StudyDocument document) => DocumentImportOutcome.Imported;
        public StudyDocument BuildDocumentFromPath(string filePath) => new() { FilePath = filePath };
    }

    private sealed class NullLifecycleService : IApplicationLifecycleService
    {
        public void Shutdown() { }
    }

    private sealed class EmptyDocumentRepository : IDocumentRepository
    {
        public List<StudyDocument> GetAll() => [];
        public StudyDocument? GetById(int id) => null;
        public List<StudyDocument> Search(string keyword) => [];
        public List<StudyDocument> Filter(string subject, string type) => [];
        public List<StudyDocument> SearchAdvanced(string keyword, string subject, string type,
            DateTime? fromDate, DateTime? toDate, double? minSize, double? maxSize, bool? isImportant) => [];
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

    private sealed class EmptyRecycleBinRepository : IRecycleBinRepository
    {
        public List<StudyDocument> GetDeletedDocuments() => [];
        public bool RestoreDocument(int id) => false;
        public bool PermanentDeleteDocument(int id) => false;
        public int EmptyRecycleBin() => 0;
        public int GetDeletedDocumentCount() => 0;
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

    private sealed class EmptyCollectionRepository : ICollectionRepository
    {
        public List<(int Id, string Name, string? Description, DateTime CreatedAt, int ItemCount)> GetAll() => [];
        public int Create(string name, string? description = null) => 0;
        public bool Update(int id, string name, string? description = null) => false;
        public bool Delete(int id) => false;
        public List<StudyDocument> GetDocuments(int collectionId) => [];
        public bool AddDocument(int collectionId, int documentId) => false;
        public bool RemoveDocument(int collectionId, int documentId) => false;
    }

    private sealed class ItemCountCollectionRepository(params (int Id, string Name, int ItemCount)[] items) : ICollectionRepository
    {
        public int GetDocumentsCalls { get; private set; }
        public int GetDocumentCountsCalls { get; private set; }

        public List<(int Id, string Name, string? Description, DateTime CreatedAt, int ItemCount)> GetAll()
            => [.. items.Select(item => (item.Id, item.Name, (string?)null, DateTime.UtcNow, item.ItemCount))];

        // グループ化クエリ 1 回で件数を返す（本番 DatabaseHelper と同じ契約）。
        public IReadOnlyDictionary<int, int> GetDocumentCounts()
        {
            GetDocumentCountsCalls++;
            return items.ToDictionary(item => item.Id, item => item.ItemCount);
        }

        public int Create(string name, string? description = null) => 0;
        public bool Update(int id, string name, string? description = null) => false;
        public bool Delete(int id) => false;
        public List<StudyDocument> GetDocuments(int collectionId)
        {
            GetDocumentsCalls++;
            return [];
        }
        public bool AddDocument(int collectionId, int documentId) => true;
        public bool RemoveDocument(int collectionId, int documentId) => false;
    }

    private sealed class EmptyRecentFileRepository : IRecentFileRepository
    {
        public List<(int Id, string Name, string? Subject, string? Type, string? FilePath, DateTime OpenedAt)> GetAll() => [];
        public bool Add(int documentId) => false;
        public void Clear() { }
    }

    private sealed class EmptySavedSearchRepository : ISavedSearchRepository
    {
        public List<SavedSearch> GetAll() => [];
        public SavedSearch? GetById(int id) => null;
        public bool NameExists(string name) => false;
        public int Add(SavedSearch savedSearch) => 0;
        public bool Update(SavedSearch savedSearch) => false;
        public bool Delete(int id) => false;
    }

    private sealed class EmptyReportRepository : IReportRepository
    {
        public List<(string Label, int Count)> GetBySubject() => [];
        public List<(string Label, int Count)> GetByType() => [];
        public List<(string Label, int Count)> GetByDay(int days = 7) => [];
        public List<(string Label, int Count)> GetByMonth(int months = 12) => [];
    }
}
