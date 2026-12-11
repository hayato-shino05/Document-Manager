using Avalonia;
using System;
using System.Threading.Tasks;
using StudyDocumentManager.Core.Services;
using StudyDocumentManager.Services;

namespace StudyDocumentManager;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called.
    [STAThread]
    public static void Main(string[] args)
    {
        CrashLogger.Log("startup", $"StudyDocumentManager {AppVersion.Current} starting.");

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            CrashLogger.Log("AppDomain", (e.ExceptionObject as Exception)
                ?? new InvalidOperationException(e.ExceptionObject?.ToString() ?? "Unknown unhandled exception."));

        TaskScheduler.UnobservedTaskException += (s, e) =>
            CrashLogger.Log("TaskScheduler", e.Exception);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            CrashLogger.Log("Main", ex);
            throw;
        }
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .ConfigureFonts(fontManager =>
                fontManager.AddFontCollection(new HaranoAjiFontCollection()))
            .WithInterFont()
            .LogToTrace();
}
