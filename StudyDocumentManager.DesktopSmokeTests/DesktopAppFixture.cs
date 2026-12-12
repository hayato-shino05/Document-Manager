using System.Diagnostics;
using System.Runtime.InteropServices;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.UIA3;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Data.Helpers;

namespace StudyDocumentManager.DesktopSmokeTests;

public sealed class DesktopAppFixture : IDisposable
{
    private static readonly TimeSpan LaunchTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(10);
    private readonly string _sourcePublishFolder;
    private readonly string _databasePath;
    private int _processId = -1;
    private bool _disposed;
    private UIA3Automation? _automation;

    static DesktopAppFixture()
    {
        // testhost が DPI-unaware のままだと、150% モニター上の座標が仮想化されクリックが
        // 別位置へ飛ぶ。プロセス全体を Per-Monitor V2 にして実座標で操作する。
        try
        {
            SetProcessDpiAwarenessContext(new IntPtr(-4));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    public DesktopAppFixture()
    {
        _sourcePublishFolder = ResolvePublishFolder();
        PublishFolder = CreateIsolatedPublishFolder(_sourcePublishFolder);

        try
        {
            _databasePath = SeedDatabase(PublishFolder);
            _automation = new UIA3Automation();
            LaunchProcess();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public Application App { get; private set; } = null!;

    public Window Window { get; private set; } = null!;

    public MainWindowPage MainWindow { get; private set; } = null!;

    public UIA3Automation Automation => _automation
        ?? throw new InvalidOperationException("UIA3Automation is not available before launch or after disposal.");

    /// <summary>
    /// キーボード入力は前面ウィンドウにしか届かない。SetForegroundWindow は他アプリが
    /// 前面だと失敗するため、要素 Focus で前面化を強制する。
    /// </summary>
    public bool EnsureForeground()
    {
        if (_processId <= 0 || HasExited(_processId))
            return false;

        var hwnd = MainWindowHandle;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (GetForegroundWindow() == hwnd)
                return true;

            if (SetForegroundWindow(hwnd))
                return GetForegroundWindow() == hwnd;

            try
            {
                Window.SetForeground();
                Window.Focus();
            }
            catch (Exception ex) when (ex is FlaUI.Core.Exceptions.FlaUIException
                                           or System.Runtime.InteropServices.COMException
                                           or InvalidOperationException)
            {
            }

            Task.Delay(200).GetAwaiter().GetResult();
        }

        return GetForegroundWindow() == hwnd;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    public string PublishFolder { get; }

    public string DatabasePath => _databasePath;

    public int ProcessId => _processId;

    public IntPtr MainWindowHandle
    {
        get
        {
            if (_processId <= 0 || HasExited(_processId))
                throw new InvalidOperationException("DocumentManager process is not running.");

            using var process = Process.GetProcessById(_processId);
            return process.MainWindowHandle;
        }
    }

    public void SeedSetting(string key, string value)
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(DesktopAppFixture));

        var database = new DatabaseHelper();
        database.SetDatabasePath(_databasePath);
        try
        {
            database.SetSetting(key, value);
        }
        finally
        {
            database.CloseAllConnections();
        }
    }

    public void RestartProcess()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(DesktopAppFixture));

        CloseCurrentProcess();
        App.Dispose();
        LaunchProcess();
    }

    /// <summary>
    /// テスト間の独立性を保つため、既知の Dashboard 状態に戻す。
    /// UI で復帰できない場合はプロセスを再起動する。
    /// </summary>
    public void ResetToDashboard()
    {
        EnsureForeground();
        MainWindow.EnsureDashboard();
        if (!MainWindow.RequiresRestart())
        {
            EnsureForeground();
            return;
        }

        RestartProcess();
        EnsureForeground();
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            CloseCurrentProcess();
        }
        finally
        {
            KillCapturedProcessIfNeeded();
            _automation?.Dispose();
            App?.Dispose();
            DeleteDirectory(PublishFolder);
        }
    }

    private static string ResolvePublishFolder()
    {
        var configured = Environment.GetEnvironmentVariable("SDM_DESKTOP_SMOKE_APP");
        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                "SDM_DESKTOP_SMOKE_APP に DocumentManager の publish folder を指定してください。通常の bin フォルダーは使用できません。");
        }

        var folder = Path.GetFullPath(configured.Trim());
        if (!Directory.Exists(folder))
            throw new InvalidOperationException($"SDM_DESKTOP_SMOKE_APP の publish folder が存在しません: {folder}");

        var normalized = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (normalized.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}debug{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}release{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"SDM_DESKTOP_SMOKE_APP は publish folder を指定してください。working tree の bin フォルダーは使用できません: {folder}");
        }

        var executable = Path.Combine(folder, "DocumentManager.exe");
        if (!File.Exists(executable))
            throw new InvalidOperationException($"publish folder に DocumentManager.exe がありません: {folder}");

        return folder;
    }

    private static string CreateIsolatedPublishFolder(string sourceFolder)
{
    var destination = Path.Combine(
        Path.GetTempPath(),
        "StudyDocumentManager.DesktopSmokeTests",
        Guid.NewGuid().ToString("N"));

    try
    {
        Directory.CreateDirectory(destination);

        foreach (var directory in Directory.GetDirectories(sourceFolder, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(sourceFolder, directory)));
        }

        foreach (var file in Directory.GetFiles(sourceFolder, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(sourceFolder, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }

        return destination;
    }
    catch (Exception copyError)
    {
        try
        {
            DeleteDirectory(destination);
        }
        catch (Exception cleanupError)
        {
            throw new AggregateException(copyError, cleanupError);
        }

        throw;
    }
}

    private static string SeedDatabase(string publishFolder)
    {
        var dataFolder = Path.Combine(publishFolder, "data");
        if (Directory.Exists(dataFolder))
            Directory.Delete(dataFolder, recursive: true);

        var databasePath = Path.Combine(dataFolder, "study_documents.db");
        var database = new DatabaseHelper();
        database.SetDatabasePath(databasePath);
        database.InitializeDatabase();
        // UI smoke は起動直後の onboarding modal と OS culture 依存の言語で揺れないよう、
        // 日本語 UI と onboarding 既完了を固定する。
        database.SetSetting("language", "Japanese");
        database.SetSetting("onboarding_completed", "true");
        database.InsertDocumentWithCatalogs(new StudyDocument
        {
            Name = "Desktop smoke document",
            Subject = "Smoke",
            Type = "Note",
            Notes = "Seeded for desktop smoke tests"
        });
        database.CloseAllConnections();
        return databasePath;
    }

    private void LaunchProcess()
    {
        var startInfo = new ProcessStartInfo(Path.Combine(PublishFolder, "DocumentManager.exe"))
        {
            WorkingDirectory = PublishFolder,
            UseShellExecute = false
        };
        startInfo.Environment["SDM_DATABASE_PATH"] = _databasePath;
        // スモークテストのウィンドウがユーザーのメイン画面を占有しないよう、サブモニター（既定 DISPLAY1）へ出す。
        startInfo.Environment["SDM_TEST_SCREEN"] = Environment.GetEnvironmentVariable("SDM_TEST_SCREEN") ?? "DISPLAY1";

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("DocumentManager process を開始できませんでした。");
        _processId = process.Id;
        App = Application.Attach(process.Id);
        Window = WaitUntil(
            () => App.GetMainWindow(_automation!)!,
            window => window is not null && window.IsAvailable,
            LaunchTimeout,
            "メインウィンドウ");
        MainWindow = new MainWindowPage(Window);
    }

    private void CloseCurrentProcess()
    {
        RequestProcessClose();
        try
        {
            WaitUntil(
                () => HasExited(_processId),
                exited => exited,
                CleanupTimeout,
                "アプリケーション終了");
        }
        catch (TimeoutException)
        {
            KillCapturedProcessIfNeeded();
        }

        if (!HasExited(_processId))
            throw new TimeoutException("アプリケーションを終了できませんでした。");
    }

    private void RequestProcessClose()
    {
        if (_processId <= 0 || HasExited(_processId))
            return;

        try
        {
            using var process = Process.GetProcessById(_processId);
            process.CloseMainWindow();
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void KillCapturedProcessIfNeeded()
    {
        if (_processId <= 0 || HasExited(_processId))
            return;

        try
        {
            using var process = Process.GetProcessById(_processId);
            process.Kill(entireProcessTree: false);
            process.WaitForExit((int)CleanupTimeout.TotalMilliseconds);
        }
        catch (ArgumentException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static bool HasExited(int processId)
    {
        if (processId <= 0)
            return true;

        try
        {
            using var process = Process.GetProcessById(processId);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    private static T WaitUntil<T>(Func<T> action, Func<T, bool> condition, TimeSpan timeout, string operation)
    {
        var stopwatch = Stopwatch.StartNew();
        Exception? lastError = null;
        while (stopwatch.Elapsed < timeout)
        {
            try
            {
                var value = action();
                if (condition(value))
                    return value;
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException)
            {
                lastError = ex;
            }

            Task.Delay(100).GetAwaiter().GetResult();
        }

        throw new TimeoutException($"{operation} が {timeout.TotalSeconds:0} 秒以内に完了しませんでした。{lastError?.Message}");
    }

    private static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
            return;

        var stopwatch = Stopwatch.StartNew();
        Exception? lastError = null;
        while (stopwatch.Elapsed < CleanupTimeout)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (IOException ex)
            {
                lastError = ex;
            }
            catch (UnauthorizedAccessException ex)
            {
                lastError = ex;
            }

            Task.Delay(100).GetAwaiter().GetResult();
        }

        throw new IOException($"一時 publish folder を削除できませんでした: {path}", lastError);
    }
}
