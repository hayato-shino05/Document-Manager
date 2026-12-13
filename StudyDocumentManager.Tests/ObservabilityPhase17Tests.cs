using System.Net;
using System.Net.Http;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Models;
using StudyDocumentManager.Services;
using StudyDocumentManager.Tests.TestDoubles;
using Xunit;

namespace StudyDocumentManager.Tests;

/// <summary>
/// Phase 17（G7）: サイレント障害は永続的な痕跡を残さなければならず、
/// 可観測性がユーザー向け契約を変えてはならない。
/// </summary>
public sealed class CrashLoggerTests : IDisposable
{
    private readonly string _directory =
        Path.Combine(Path.GetTempPath(), $"sdm_crash_{Guid.NewGuid():N}");

    public CrashLoggerTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        CrashLogger.SetLogDirectory(null);
        try { Directory.Delete(_directory, recursive: true); }
        catch { /* ベストエフォートの後片付け */ }
    }

    [Fact]
    public void Log_WritesTimestampSourceAndExceptionType()
    {
        CrashLogger.SetLogDirectory(_directory);

        CrashLogger.Log("unit-test", new InvalidOperationException("boom"));

        var text = File.ReadAllText(CrashLogger.LogPath);
        // 永続的な痕跡: 各エントリは不変に並べ替え可能な UTC オフセット非依存の
        // タイムスタンプで始まるため、運用者はロケール書式を解析せずに障害を並べられる。
        var firstLine = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)[0];
        var timestamp = firstLine.Split(']')[0].TrimStart('[');
        Assert.True(
            DateTime.TryParseExact(timestamp, "yyyy-MM-dd'T'HH:mm:ss.fff",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed),
            $"Timestamp '{timestamp}' is not yyyy-MM-dd'T'HH:mm:ss.fff.");
        Assert.InRange(parsed, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(5));
        Assert.Contains("[unit-test]", text);
        Assert.Contains("InvalidOperationException", text);
        Assert.Contains("boom", text);
    }

    [Fact]
    public void Log_WhenFileReachesCap_RotatesAndKeepsAtMostFiveFiles()
    {
        CrashLogger.SetLogDirectory(_directory);

        for (var index = 0; index < 6; index++)
            CrashLogger.Log("rotation", new InvalidOperationException(new string('x', 1_100_000)));

        Assert.True(File.Exists(Path.Combine(_directory, "crash.log.1")));
        Assert.True(Directory.GetFiles(_directory).Length <= CrashLogger.MaxFiles);
    }

    [Fact]
    public void Log_WhenDirectoryIsUnusable_DoesNotThrow()
    {
        var blocker = Path.Combine(_directory, "blocker");
        File.WriteAllText(blocker, "not a directory");
        CrashLogger.SetLogDirectory(blocker);

        var exception = Record.Exception(() => CrashLogger.Log("unit-test", new InvalidOperationException("boom")));

        Assert.Null(exception);
    }

    [AvaloniaFact]
    public void DispatcherUnhandledException_Handler_WritesCrashLog()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sdm_dispatcher_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        CrashLogger.SetLogDirectory(directory);
        // ディスパッチャのジョブポンプを止めずに、アプリレベルのハンドラが書いた
        // 診断情報を検証できるよう、フレームワークの再スローを抑止する。
        DispatcherUnhandledExceptionEventHandler suppress = (_, args) => args.Handled = true;
        Dispatcher.UIThread.UnhandledException += suppress;
        try
        {
            Dispatcher.UIThread.Post(() => throw new InvalidOperationException("phase17-dispatcher-boom"));
            Dispatcher.UIThread.RunJobs();

            Assert.True(File.Exists(CrashLogger.LogPath), "Dispatcher unhandled exception must reach crash.log.");
            Assert.Contains("InvalidOperationException", File.ReadAllText(CrashLogger.LogPath));
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= suppress;
            CrashLogger.SetLogDirectory(null);
            try { Directory.Delete(directory, recursive: true); }
            catch { /* ベストエフォートの後片付け */ }
        }
    }
    [Fact]
    public void ProductionLog_PersistsWarningsAndErrorsToCrashLog()
    {
        CrashLogger.SetLogDirectory(_directory);

        var log = new CrashLog();
        log.Information("trace-only noise");
        log.Warning("watcher degraded", new IOException("folder gone"));
        log.Error("backup failed");

        var text = File.ReadAllText(CrashLogger.LogPath);
        Assert.DoesNotContain("trace-only noise", text);
        Assert.Contains("watcher degraded", text);
        Assert.Contains("IOException", text);
        Assert.Contains("backup failed", text);
    }
}

public sealed class AnalyticsObservabilityTests
{
    [Fact]
    public async Task CaptureAsync_NonSuccessStatus_IncrementsCounterAndLogs()
    {
        var log = new FakeLog();
        using var client = new HttpClient(new StatusHandler(HttpStatusCode.BadRequest))
        {
            BaseAddress = new Uri("https://analytics.example/")
        };
        var service = new AnalyticsService(client, new IdentityStub(), new PlatformStub(), log);

        await service.CaptureAsync("app_opened");

        Assert.Equal(1, service.FailedCaptureCount);
        Assert.Contains(log.Entries, entry =>
            entry.Level == "Warning" && entry.Message.Contains("400", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CaptureAsync_TransportFailure_IncrementsCounterWithoutThrowing()
    {
        var log = new FakeLog();
        using var client = new HttpClient(new ThrowingHandler())
        {
            BaseAddress = new Uri("https://analytics.example/")
        };
        var service = new AnalyticsService(client, new IdentityStub(), new PlatformStub(), log);

        var exception = await Record.ExceptionAsync(() => service.CaptureAsync("session_started"));

        Assert.Null(exception);
        Assert.Equal(1, service.FailedCaptureCount);
        Assert.Contains(log.Entries, entry => entry.Level == "Warning");
    }

    private sealed class StatusHandler(HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(statusCode));
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new HttpRequestException("analytics down");
    }

    private sealed class IdentityStub : IInstallationIdentityService
    {
        public string GetInstallationId() => "installation-123";
        public void DeleteInstallationId() { }
    }

    private sealed class PlatformStub : IPlatformInfo
    {
        public bool IsLinux => false;
        public string AnalyticsPlatform => "windows";
    }
}

public sealed class FolderWatchObservabilityTests
{
    [Fact]
    public void AdapterError_SetsErrorState_AndLogsWithFolderContext()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"sdm_watch_obs_{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var repo = new FakeWatchedFolderRepository();
            var log = new FakeLog();
            var factory = new FakeWatchedFolderWatcherFactory();
            var service = new FolderWatchService(repo, factory, log, new FakeLocalizationService());
            repo.Add(new Core.Entities.WatchedFolder { FolderPath = directory, Enabled = true });
            service.Start();

            factory.Created[0].RaiseAdapterError();

            var item = service.Folders[0];
            Assert.Equal(Core.Entities.WatcherStatus.Error, item.WatcherStatus);
            Assert.Equal("WF_Error_WatcherFault", item.WatcherErrorKey);
            Assert.Contains(log.Entries, entry => entry.Level == "Error" && entry.Message.Contains("adapter error"));
        }
        finally
        {
            try { Directory.Delete(directory, recursive: true); }
            catch { /* ベストエフォートの後片付け */ }
        }
    }
}

public sealed class BackupObservabilityTests
{
    [Fact]
    public void CreateVersion_WhenBackupThrows_LogsErrorAndReturnsNull()
    {
        var log = new FakeLog();
        var service = new VersionedBackupService(new ThrowingBackupRepository(), new InMemorySettingsService(), log);

        var created = service.CreateVersion();

        Assert.Null(created);
        Assert.Contains(log.Entries, entry => entry.Level == "Error" && entry.Message.Contains("backup"));
    }

    private sealed class ThrowingBackupRepository : IFileIntegrityRepository
    {
        public string DatabasePath => Path.Combine(Path.GetTempPath(), "phase17_backup", "study_documents.db");
        public bool UpdateDocumentPath(int id, string newPath) => true;
        public bool ClearDocumentPath(int id) => true;
        public bool BackupDatabase(string destPath, bool overwrite) => throw new IOException("disk full");
        public bool CanRestoreDatabase(string sourcePath) => false;
        public bool RestoreDatabase(string sourcePath) => false;
    }
}

public sealed class DashboardClipboardObservabilityTests
{
    [Fact]
    public async Task CopyName_WhenClipboardThrows_SurfacesErrorStatus()
    {
        var model = new DashboardModel(
            null!, null!, null!, null!, null!,
            null!, null!, null!, null!,
            new ThrowingClipboardService(),
            null!, null!, null!,
            new FakeLocalizationService())
        {
            SelectedDocument = new Core.Entities.StudyDocument { Id = 1, Name = "report.pdf" }
        };

        await model.CopyNameCommand.ExecuteAsync(null);

        Assert.Equal("Msg_Error", model.StatusText);
    }

    private sealed class ThrowingClipboardService : IClipboardService
    {
        public Task SetTextAsync(string text) => throw new InvalidOperationException("clipboard unavailable");
    }
}
