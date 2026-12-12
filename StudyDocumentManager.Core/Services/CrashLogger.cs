using System.Text;

namespace StudyDocumentManager.Core.Services;

/// <summary>
/// 未処理例外ハンドラーと診断呼び出し元が共有するクラッシュログの唯一の所有者。
/// 追記するのはパス、例外型、メッセージのみで、シークレットや文書内容は決して含めない。
/// <see cref="MaxFileBytes"/> でローテーションし、最大 <see cref="MaxFiles"/> 個のファイルを保持する。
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
        Log(source, Describe(exception));
    }

    // InnerException をたどり、ラッパー例外（ロールバック失敗、復元失敗、
    // AggregateException）でも根本原因の型・メッセージ・スタックをログに残す。
    public static string Describe(Exception exception)
    {
        var text = new StringBuilder();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (text.Length > 0)
                text.Append(" --> ");
            text.Append(current.GetType().Name).Append(": ").Append(current.Message);
            if (!string.IsNullOrWhiteSpace(current.StackTrace))
                text.Append(Environment.NewLine).Append(current.StackTrace);
        }

        return text.ToString();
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
                // UTF-8 バイト数で上限を測る。パスや例外テキストはマルチバイト文字を
                // 常時含むため、文字数で判定すると MaxFileBytes を超過してしまう。
                var lineBytes = Encoding.UTF8.GetByteCount(line);
                if (lineBytes > MaxFileBytes)
                {
                    line = TruncateToByteCap(line, MaxFileBytes);
                    lineBytes = Encoding.UTF8.GetByteCount(line);
                }

                if (File.Exists(path) && new FileInfo(path).Length + lineBytes > MaxFileBytes)
                    Rotate(directory, path);

                File.AppendAllText(path, line);
            }
            catch (Exception)
            {
                // ログ処理が元の障害を覆い隠してはならない。
            }
        }
    }

    // 文字境界で切り詰め、ファイルが常に有効な UTF-8 を保つようにする。
    private static string TruncateToByteCap(string text, long maxBytes)
    {
        const string marker = "...[truncated]";
        var budget = maxBytes - Encoding.UTF8.GetByteCount(marker + Environment.NewLine);
        var byteCount = 0;
        var length = 0;
        while (length < text.Length)
        {
            var charLength = char.IsHighSurrogate(text[length]) && length + 1 < text.Length ? 2 : 1;
            var next = Encoding.UTF8.GetByteCount(text.AsSpan(length, charLength));
            if (byteCount + next > budget)
                break;
            byteCount += next;
            length += charLength;
        }

        return text[..length] + marker + Environment.NewLine;
    }

    private static void Rotate(string directory, string path)
    {
        var oldest = Path.Combine(directory, $"{FileName}.{MaxFiles - 1}");
        TryDelete(oldest);
        for (var index = MaxFiles - 2; index >= 1; index--)
        {
            var from = Path.Combine(directory, $"{FileName}.{index}");
            if (!File.Exists(from))
                continue;
            MoveOrCopy(from, Path.Combine(directory, $"{FileName}.{index + 1}"));
        }

        MoveOrCopy(path, Path.Combine(directory, $"{FileName}.1"));
    }

    // 別インスタンスがログを読み取り中だと File.Move は削除権限で失敗する。
    // 読み取り中のコピーは成功するため、コピー後に元ファイルだけを best effort で消す。
    private static void MoveOrCopy(string source, string destination)
    {
        try
        {
            File.Move(source, destination, overwrite: true);
        }
        catch (IOException)
        {
            File.Copy(source, destination, overwrite: true);
            TryDelete(source);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // ログのローテーションは best effort。次回の追記時に再試行される。
        }
    }

    // DatabaseHelper.GetDefaultDatabasePath と揃え、ログを稼働中DBの隣に置く。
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
