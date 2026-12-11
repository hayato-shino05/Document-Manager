using System.Diagnostics;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Helpers;

namespace StudyDocumentManager.Services;

/// <summary>
/// <see cref="IFileIntegrityRepository"/> を介したバージョン付きバックアップ。
/// 稼働中データベースのタイムスタンプ付きコピーを <c>&lt;db-folder&gt;/backups</c> に保存し、
/// 永続化された保持件数に従って古いものを削除する。
/// 稼働中データベースのファイルは、呼び出し側の明示的な確認後に <see cref="Restore"/> が
/// 実行された場合にのみ書き換えられる。
/// </summary>
public class VersionedBackupService : IVersionedBackupService
{
    private const string RetentionSettingKey = "backup_retention_count";
    private const int DefaultRetentionCount = 10;
    private const int MaxRetentionCount = 100;

    private readonly IFileIntegrityRepository _repo;
    private readonly ISettingsService _settings;
    private readonly ILog? _log;

    public VersionedBackupService(IFileIntegrityRepository repo, ISettingsService settings, ILog? log = null)
    {
        _repo = repo;
        _settings = settings;
        _log = log;
    }

    public string BackupDirectory => Path.Combine(
        Path.GetDirectoryName(_repo.DatabasePath) ?? ".",
        "backups");

    public int RetentionCount
    {
        get
        {
            var raw = _settings.GetSetting(RetentionSettingKey);
            return int.TryParse(raw, out var value)
                ? Math.Clamp(value, 1, MaxRetentionCount)
                : DefaultRetentionCount;
        }
        set
        {
            var clamped = Math.Clamp(value, 1, MaxRetentionCount);
            _settings.SetSetting(RetentionSettingKey,
                clamped.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public IReadOnlyList<BackupVersionInfo> ListVersions()
    {
        if (!Directory.Exists(BackupDirectory))
            return [];

        var files = Directory.GetFiles(BackupDirectory, "*.db");
        var result = new List<BackupVersionInfo>(files.Length);
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            result.Add(new BackupVersionInfo(
                file,
                ParseTimestampFromName(file) ?? info.LastWriteTime,
                info.Length,
                IsValid: false,
                IsLatest: false));
        }

        result.Sort((a, b) => b.CreatedAtLocal.CompareTo(a.CreatedAtLocal));

        var validated = new List<BackupVersionInfo>(result.Count);
        for (var i = 0; i < result.Count; i++)
        {
            var candidate = result[i];
            validated.Add(candidate with
            {
                IsValid = IsRestorable(candidate.FilePath),
                IsLatest = i == 0
            });
        }

        return validated;
    }

    public BackupVersionInfo? GetLatest()
    {
        // 最新のバックアップが破損している場合でも、有効な最新版を返す。
        // 無効な最新ファイルだけが存在する場合は null を返す。
        foreach (var version in ListVersions())
        {
            if (version.IsValid)
                return version with { IsLatest = true };
        }

        return null;
    }

    public BackupVersionInfo? CreateVersion()
    {
        try
        {
            Directory.CreateDirectory(BackupDirectory);
            var destination = Path.Combine(BackupDirectory, BuildFileName(DateTime.Now));

            // タイムスタンプの分解能は秒単位。既存ファイルを上書きせず一意性を保証する。
            var attempt = 0;
            while (File.Exists(destination) && attempt < 5)
            {
                attempt++;
                destination = Path.Combine(BackupDirectory, BuildFileName(DateTime.Now.AddSeconds(attempt)));
            }

            if (!_repo.BackupDatabase(destination, overwrite: false))
                return null;

            PruneRetention();

            var info = new FileInfo(destination);
            return new BackupVersionInfo(
                destination,
                ParseTimestampFromName(destination) ?? info.LastWriteTime,
                info.Length,
                IsValid: true,
                IsLatest: true);
        }
        catch (Exception ex)
        {
            _log?.Error($"Versioned backup creation failed in '{BackupDirectory}'.", ex);
            return null;
        }
    }

    public RestorePlan? PlanRestore(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath)
            || !File.Exists(sourcePath)
            || !IsRestorable(sourcePath))
            return null;

        var info = new FileInfo(sourcePath);
        return new RestorePlan(
            sourcePath,
            ParseTimestampFromName(sourcePath) ?? info.LastWriteTime,
            _repo.DatabasePath,
            _repo.GetDocumentCount());
    }

    public RestoreOutcome Restore(string sourcePath)
    {
        if (!IsRestorable(sourcePath))
            return new RestoreOutcome(false, RestartRequired: false, ErrorKey: "RC_ErrorInvalidVersion");

        try
        {
            if (_repo.RestoreDatabase(sourcePath))
                return new RestoreOutcome(true, RestartRequired: true, ErrorKey: null);

            // RestoreDatabase は原因を握りつぶして false を返すため、失敗した復元の
            // 痕跡はこのログだけが残す。
            _log?.Error($"Database restore failed for backup '{sourcePath}'.");
            return new RestoreOutcome(false, RestartRequired: false, ErrorKey: "RC_ErrorRestoreFailed");
        }
        catch (DatabaseRestoreRollbackFailedException ex)
        {
            _log?.Error($"Database restore rollback failed. Rollback copy: {ex.RollbackCopyPath}", ex);
            return new RestoreOutcome(
                false,
                RestartRequired: false,
                ErrorKey: "RC_ErrorRestoreRollbackFailed");
        }
    }

    public int PruneRetention()
    {
        try
        {
            if (!Directory.Exists(BackupDirectory))
                return 0;

            var retention = RetentionCount;
            var versions = ListVersions();
            var removed = 0;
            for (var i = retention; i < versions.Count; i++)
            {
                try
                {
                    File.Delete(versions[i].FilePath);
                    removed++;
                }
                catch (IOException ex)
                {
                    _log?.Warning($"Could not prune backup '{versions[i].FilePath}'.", ex);
                }
                catch (UnauthorizedAccessException ex)
                {
                    _log?.Warning($"Access denied while pruning backup '{versions[i].FilePath}'.", ex);
                }
            }

            return removed;
        }
        catch (Exception ex)
        {
            _log?.Warning($"Versioned backup retention pruning failed for '{BackupDirectory}'.", ex);
            return 0;
        }
    }

    public int EnsureFreshBackup(TimeSpan maxAge)
    {
        try
        {
            var latest = GetLatest();
            if (latest is not null && latest.IsValid && DateTime.Now - latest.CreatedAtLocal < maxAge)
                return 0;

            return CreateVersion() is null ? 0 : 1;
        }
        catch (Exception ex)
        {
            _log?.Warning("Versioned backup freshness check failed.", ex);
            return 0;
        }
    }

    private bool IsRestorable(string path)
    {
        try
        {
            return File.Exists(path) && _repo.CanRestoreDatabase(path);
        }
        catch (Exception ex)
        {
            _log?.Warning($"Backup candidate could not be validated: '{path}'.", ex);
            return false;
        }
    }

    internal static string BuildFileName(DateTime localTime)
        => $"study_documents_v{localTime:yyyyMMdd_HHmmss}.db";

    private static DateTime? ParseTimestampFromName(string filePath)
    {
        var name = Path.GetFileName(filePath);
        const string prefix = "study_documents_v";
        const string suffix = ".db";
        if (name.Length <= prefix.Length + suffix.Length
            || !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            return null;

        var stamp = name[prefix.Length..^suffix.Length];
        return DateTime.TryParseExact(
            stamp,
            "yyyyMMdd_HHmmss",
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None,
            out var value)
                ? value
                : null;
    }
}
