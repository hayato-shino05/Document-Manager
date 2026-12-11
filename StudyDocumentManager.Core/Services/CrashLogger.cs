using System.Text;

namespace StudyDocumentManager.Core.Services;

/// <summary>
/// Single owner of the crash log shared by unhandled-exception handlers and
/// diagnostics call sites. Appends only paths, exception types and messages;
/// never secrets or document contents. Rotates at <see cref="MaxFileBytes"/>
/// and keeps at most <see cref="MaxFiles"/> files.
/// </summary>
public static class CrashLogger
{
    public const int MaxFiles = 5;
    public const long MaxFileBytes = 1024 * 1024;
    private const string FileName = "crash.log";

    private static readonly object Sync = new();
    private static string? _directory;

    public static string LogPath => Path.Combine(ResolveDirectory(), FileName);

    public static void SetLogDirectory(string? directory)
    {
        lock (Sync)
            _directory = directory;
    }

    public static void Log(string source, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Log(source, $"{exception.GetType().Name}: {exception.Message}{Environment.NewLine}{exception.StackTrace}");
    }

    public static void Log(string source, string message)
    {
        var line = new StringBuilder()
            .Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture)).Append("] ")
            .Append('[').Append(source).Append("] ")
            .Append(message)
            .Append(Environment.NewLine)
            .ToString();

        lock (Sync)
        {
            try
            {
                var directory = ResolveDirectory();
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, FileName);
                // shortcut: a single entry larger than MaxFileBytes still exceeds the cap, rotate before the next one.
                if (File.Exists(path) && new FileInfo(path).Length + line.Length > MaxFileBytes)
                    Rotate(directory, path);
                File.AppendAllText(path, line);
            }
            catch (Exception)
            {
                // Logging must never mask the original failure.
            }
        }
    }

    private static void Rotate(string directory, string path)
    {
        var oldest = Path.Combine(directory, $"{FileName}.{MaxFiles - 1}");
        if (File.Exists(oldest))
            File.Delete(oldest);
        for (var index = MaxFiles - 2; index >= 1; index--)
        {
            var from = Path.Combine(directory, $"{FileName}.{index}");
            if (!File.Exists(from))
                continue;
            File.Move(from, Path.Combine(directory, $"{FileName}.{index + 1}"), overwrite: true);
        }
        File.Move(path, Path.Combine(directory, $"{FileName}.1"), overwrite: true);
    }

    // Matches DatabaseHelper.GetDefaultDatabasePath so logs sit beside the live database.
    private static string ResolveDirectory()
    {
        if (_directory is not null)
            return _directory;

        var configuredDatabasePath = Environment.GetEnvironmentVariable("SDM_DATABASE_PATH");
        if (!string.IsNullOrWhiteSpace(configuredDatabasePath) && Path.IsPathFullyQualified(configuredDatabasePath))
            return Path.GetDirectoryName(Path.GetFullPath(configuredDatabasePath))!;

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

        return Path.Combine(localAppData, "StudyDocumentManager", "data");
    }
}
