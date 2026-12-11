using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using StudyDocumentManager.Core;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Models;
using StudyDocumentManager.Views;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Helpers;
using StudyDocumentManager.Data.Repositories;
using StudyDocumentManager.Data.Services;
using StudyDocumentManager.Services;

namespace StudyDocumentManager;

public partial class App : Application
{
    public static ServiceProvider? Services { get; private set; }
    private static int _sessionStarted;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;

        RemoveDataAnnotationsValidationPlugin();
        var osCulture = CultureInfo.CurrentUICulture;
        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        var db = Services.GetRequiredService<DatabaseHelper>();
        db.InitializeDatabase();

        // シングルトンのフォルダ監視サービスを開始し、画面ナビゲーションを跨いでも監視を継続する。
        // 停止されるのはアプリケーション終了時のみである。
        // UI スレッドで実行する必要がある：Start/ReloadConfig は ObservableCollection を変更し、
        // バインドされたコントロールが UI スレッド上で要求する StateChanged を発生させる。
        // ウォッチャのバックグラウンド コールバック（致命的なアダプタ エラー）は Dispatcher を
        // 経由して UI スレッドへ戻され、エンティティのプロパティ変更が安全に保たれる。
        var folderWatch = Services.GetRequiredService<IFolderWatchService>();
        folderWatch.UiThreadMarshal = action => Dispatcher.UIThread.Post(action);
        try
        {
            folderWatch.Start();
        }
        catch (Exception ex)
        {
            CrashLogger.Log("folder-watch", ex);
        }

        // Versioned backup housekeeping: keep a fresh restore point without blocking startup.
        // Import inbox housekeeping: drop stale processed/held/failed rows so the table
        // does not grow unbounded. Both run off the UI thread.
        _ = Task.Run(() =>
        {
            try
            {
                Services.GetRequiredService<IVersionedBackupService>().EnsureFreshBackup(TimeSpan.FromHours(24));
            }
            catch (Exception ex)
            {
                CrashLogger.Log("versioned-backup", ex);
            }

            try
            {
                var inbox = Services.GetRequiredService<IImportInboxRepository>();
                inbox.PurgeOldRows(TimeSpan.FromDays(30));
            }
            catch (Exception ex)
            {
                CrashLogger.Log("import-inbox-purge", ex);
            }
        });

        var localization = Services.GetRequiredService<LocalizationService>();
        var settings = Services.GetRequiredService<ISettingsService>();
        InitializeLanguage(localization, settings, osCulture);

        // Avalonia needs the concrete type (implements INotifyPropertyChanged) for indexer binding refresh
        Resources["Loc"] = localization;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var mainModel = Services.GetRequiredService<MainWindowModel>();

            var navService = Services.GetRequiredService<NavigationService>();
            navService.SetMainModel(mainModel);

            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;

            desktop.Exit += (_, _) => folderWatch.Dispose();

            desktop.MainWindow = new MainWindow(
                () => Services.GetRequiredService<OnboardingModel>())
            {
                DataContext = mainModel
            };

            var analytics = Services.GetRequiredService<IAnalyticsService>();
            AnalyticsDispatch.Capture(analytics, "app_opened");
            if (Interlocked.Exchange(ref _sessionStarted, 1) == 0)
                AnalyticsDispatch.Capture(analytics, "session_started");
        }

        base.OnFrameworkInitializationCompleted();
    }


    // 未処理の UI スレッド例外も crash.log に残す。Handled は false のままにして
    // アプリの異常終了を隠さない（診断のみが目的）。
    private static void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
        => CrashLogger.Log("Dispatcher", e.Exception);

    private static void InitializeLanguage(LocalizationService localization, ISettingsService settings, CultureInfo osCulture)
    {
        var savedLanguage = settings.GetSetting("language");
        using var handoff = SupportedLanguageResolver.TryClaimInstallerLanguage();
        if (handoff is null)
        {
            localization.SetLanguage(SupportedLanguageResolver.Resolve(savedLanguage, osCulture).Language);
            return;
        }

        var resolution = SupportedLanguageResolver.Resolve(savedLanguage, handoff.Language, osCulture);
        if (!resolution.UsedSavedLanguage)
            settings.SetSetting("language", resolution.Language.ToString());

        handoff.Complete();
        localization.SetLanguage(resolution.Language);
    }

    internal static string GetStartupDiagnosticsPath()
    {
        var configuredPath = Environment.GetEnvironmentVariable(FileStartupDiagnostics.EnvironmentVariableName);
        try
        {
            if (!string.IsNullOrWhiteSpace(configuredPath) && Path.IsPathFullyQualified(configuredPath))
                return Path.GetFullPath(configuredPath);
        }
        catch (ArgumentException)
        {
            configuredPath = null;
        }

        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        if (string.IsNullOrWhiteSpace(localAppData) || !Path.IsPathFullyQualified(localAppData))
        {
            localAppData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local",
                "share");
        }

        return Path.Combine(localAppData, "StudyDocumentManager", "logs", "startup.log");
    }

    private static void RemoveDataAnnotationsValidationPlugin()
    {
        var validators = Avalonia.Data.Core.Plugins.BindingPlugins.DataValidators;
        for (var index = validators.Count - 1; index >= 0; index--)
        {
            if (validators[index] is Avalonia.Data.Core.Plugins.DataAnnotationsValidationPlugin)
                validators.RemoveAt(index);
        }
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        // Infrastructure
        services.AddSingleton<IStartupDiagnostics>(_ => new FileStartupDiagnostics(GetStartupDiagnosticsPath()));
        services.AddSingleton<DatabaseHelper>();

        // Repositories
        services.AddSingleton<DocumentRepository>();
        services.AddSingleton<IDocumentRepository>(sp => sp.GetRequiredService<DocumentRepository>());
        services.AddSingleton<IRecycleBinRepository>(sp => sp.GetRequiredService<DocumentRepository>());
        services.AddSingleton<IBulkOperationRepository>(sp => sp.GetRequiredService<DocumentRepository>());
        services.AddSingleton<IFileIntegrityRepository>(sp => sp.GetRequiredService<DocumentRepository>());
        services.AddSingleton<IUndoRepository>(sp => sp.GetRequiredService<DocumentRepository>());
        services.AddSingleton<IImportInboxRepository, ImportInboxRepository>();
        services.AddSingleton<IWatchedFolderRepository, WatchedFolderRepository>();
        services.AddSingleton<ICategoryRepository, CategoryRepository>();
        services.AddSingleton<ICollectionRepository, CollectionRepository>();
        services.AddSingleton<IPersonalNoteRepository, PersonalNoteRepository>();
        services.AddSingleton<IRelatedDocumentRepository, RelatedDocumentRepository>();
        services.AddSingleton<IRecentFileRepository, RecentFileRepository>();
        services.AddSingleton<IReportRepository, ReportRepository>();
        services.AddSingleton<ISavedSearchRepository, SavedSearchRepository>();
        services.AddSingleton<IAssignmentRepository, AssignmentRepository>();
        services.AddSingleton<ISettingsService, SettingsRepository>();
        services.AddSingleton<PersonalDocumentArchiveRepository>();
        services.AddSingleton<IOfficeMetadataRepository, OfficeMetadataRepository>();

        // Services
        services.AddKeyedSingleton<HttpClient>("Analytics", (_, _) =>
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            var endpoint = Environment.GetEnvironmentVariable("STUDY_DOCUMENT_ANALYTICS_URL");
            if (Uri.TryCreate(endpoint, UriKind.Absolute, out var baseAddress))
                client.BaseAddress = baseAddress;
            return client;
        });
        services.AddSingleton<IPlatformInfo, PlatformInfo>();
        services.AddSingleton<IInstallationIdentityService, InstallationIdentityService>();
        services.AddSingleton<IAnalyticsService>(sp => new AnalyticsService(
            sp.GetRequiredKeyedService<HttpClient>("Analytics"),
            sp.GetRequiredService<IInstallationIdentityService>(),
            sp.GetRequiredService<IPlatformInfo>(),
            sp.GetRequiredService<ILog>()));
        services.AddSingleton<NavigationService>();
        services.AddSingleton<INavigationService>(sp => sp.GetRequiredService<NavigationService>());
        services.AddSingleton<DialogService>();
        services.AddSingleton<IDialogService>(sp => sp.GetRequiredService<DialogService>());
        services.AddSingleton<IFileDialogService>(sp => sp.GetRequiredService<DialogService>());
        services.AddSingleton<ICustomDialogService>(sp => sp.GetRequiredService<DialogService>());
        services.AddSingleton<DroppedFileImportService>();
        services.AddSingleton<IDroppedFileImportService>(sp => sp.GetRequiredService<DroppedFileImportService>());
        services.AddSingleton<IApplicationLifecycleService, ApplicationLifecycleService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<IProcessLauncherService, ProcessLauncherService>();
        services.AddSingleton<IExportService, CsvExportService>();
        services.AddSingleton<IPersonalDocumentArchiveService, PersonalDocumentArchiveService>();
        services.AddSingleton<IBackupService, DatabaseBackupService>();
services.AddSingleton<IVersionedBackupService, VersionedBackupService>();
        services.AddSingleton<LocalizationService>();
        services.AddSingleton<ILocalizationService>(sp => sp.GetRequiredService<LocalizationService>());
        services.AddSingleton<IUpdateService, Services.UpdateService>();
        services.AddSingleton<IToastService, Services.ToastService>();
        services.AddSingleton<UndoService>();
        services.AddSingleton<IUndoService>(sp => sp.GetRequiredService<UndoService>());
        services.AddSingleton<IUndoApplier, UndoApplier>();
        services.AddSingleton<IDuplicateReviewService, DuplicateReviewService>();

        // Watched Folder / file-system watcher
        services.AddSingleton<ILog, CrashLog>();
        services.AddSingleton<IFileSystemWatcherAdapterFactory, FileSystemWatcherAdapterFactory>();
        services.AddSingleton<IWatchedFolderWatcherFactory, WatchedFolderWatcherFactory>();
        services.AddSingleton<IFolderWatchService, FolderWatchService>();

        // モデル — メイン
        services.AddSingleton<MainWindowModel>();
        services.AddTransient<OnboardingModel>();
        services.AddTransient<DashboardModel>();

        // モデル — 文書
        services.AddTransient<AddEditModel>();
        services.AddTransient<BatchImportModel>();
        services.AddTransient<ImportInboxModel>();
        services.AddTransient<WatchedFolderModel>();
        services.AddTransient<BulkDeleteModel>();
        services.AddTransient<DuplicateDetectionModel>();
        services.AddTransient<PersonalNoteModel>();
        services.AddTransient<RelatedDocumentsModel>();

        // モデル — 管理
        services.AddTransient<CategoryManagementModel>();
        services.AddTransient<CollectionManagementModel>();
        services.AddTransient<RecycleBinModel>();
services.AddTransient<RecoveryCenterModel>();
        services.AddTransient<FileIntegrityCheckModel>();
        services.AddTransient<SmartViewsModel>();
        services.AddTransient<StudentWorkspaceModel>();
        services.AddTransient<OfficeWorkspaceModel>();

        // モデル — レポート
        services.AddTransient<ReportModel>();
        services.AddTransient<TreeMapModel>();

        // モデル — ユーティリティ
        services.AddTransient<RecentFilesModel>();
    }
}
