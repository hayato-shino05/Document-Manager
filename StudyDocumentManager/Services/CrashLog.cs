using System.Diagnostics;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;

namespace StudyDocumentManager.Services;

/// <summary>
/// Production <see cref="ILog"/>: warnings and errors persist to crash.log so a
/// watcher/backup/analytics failure leaves evidence after the app exits. Information
/// stays trace-only to keep the file small.
/// </summary>
public sealed class CrashLog : ILog
{
    public void Information(string message) => Trace.TraceInformation(message);

    public void Warning(string message, Exception? exception = null)
        => CrashLogger.Log("warning", Format(message, exception));

    public void Error(string message, Exception? exception = null)
        => CrashLogger.Log("error", Format(message, exception));

    private static string Format(string message, Exception? exception)
        => exception is null ? message : $"{message} {exception.GetType().Name}: {exception.Message}";
}
