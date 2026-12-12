namespace StudyDocumentManager.Core.Services;

/// <summary>
/// ファイル拡張子からドキュメント種別ラベルを判定するユーティリティ
/// DB に格納する種別名を返す — プラットフォーム非依存
/// </summary>
public static class FileTypeDetector
{
    /// <summary>
    /// 判定不能な拡張子の種別名。この値は「未対応」の意味なので、取り込み対象の
    /// 判定（<see cref="IsSupportedDocument"/>）でも同じ定数を参照する。
    /// </summary>
    public const string OtherType = "Other";

    private static readonly HashSet<string> TemporaryExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".tmp", ".temp", ".part", ".partial", ".crdownload"
    };

    /// <summary>
    /// 共通の取り込み可否判定。一時ファイル（Office のロックファイル <c>~$...</c>、
    /// ダウンロード中の断片）と種別判定不能な拡張子は取り込まない。
    /// ドラッグ&amp;ドロップ（Dashboard / AddEdit / Batch Import）、フォルダ監視スキャンの
    /// すべての取り込み経路がこの判定を使う。
    /// </summary>
    public static bool IsSupportedDocument(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return false;
        if (IsTemporaryFile(filePath))
            return false;
        return DetectFromPath(filePath) != OtherType;
    }

    /// <summary>
    /// 一時ファイル／進行中の書き込みを検出する。OS の作成イベントは書き込み途中の
    /// ファイルでも発火するため、取り込み側はこの判定で除外する。
    /// </summary>
    public static bool IsTemporaryFile(string filePath)
    {
        var name = Path.GetFileName(filePath);
        if (name.StartsWith("~$", StringComparison.Ordinal))
            return true;
        return TemporaryExtensions.Contains(Path.GetExtension(name));
    }

    /// <summary>
    /// 拡張子 → ドキュメント種別ラベル（例: ".pdf" → "PDF"）
    /// </summary>
    public static string Detect(string extension) => extension.ToLowerInvariant() switch
    {
        ".pdf"                          => "PDF",
        ".doc"  or ".docx" or ".odt"   => "Word",
        ".ppt"  or ".pptx" or ".odp"   => "PowerPoint",
        ".xls"  or ".xlsx" or ".ods" or ".csv" => "Excel",
        ".txt"  or ".md"  or ".rtf"    => "Document",

        ".tsv" or
        ".json" or ".xml" or
        ".yaml" or ".yml"              => "Data",

        ".py" or ".ipynb" or
        ".js" or ".ts" or
        ".html" or ".htm" or ".css" or
        ".c" or ".h" or ".cpp" or ".cxx" or
        ".java" or ".kt" or
        ".rs" or ".go" or ".rb" or
        ".php" or ".cs" or ".vb" or
        ".sh" or ".bat" or ".ps1" or
        ".sql" or ".r" or ".m"         => "Code",

        ".epub" or ".mobi" or
        ".azw" or ".azw3" or ".fb2"   => "Book",

        ".jpg"  or ".jpeg" or
        ".png"  or ".gif"  or
        ".bmp"  or ".ico"  or
        ".tiff" or ".tif"  or
        ".webp" or ".svg"  or
        ".raw"  or ".heic" or ".heif" => "Image",

        ".mp4" or ".avi" or ".mkv" or
        ".mov" or ".wmv" or ".webm" or
        ".flv" or ".m4v" or ".3gp" or
        ".mpg" or ".mpeg"              => "Video",

        ".mp3" or ".wav" or ".flac" or
        ".m4a" or ".aac" or ".ogg" or
        ".wma" or ".opus" or ".ape"   => "Audio",

        ".zip" or ".rar" or ".7z" or
        ".tar" or ".gz" or ".bz2" or
        ".xz"  or ".zst"              => "Archive",

        ".psd" or ".ai" or ".xd" or
        ".fig" or ".sketch" or ".indd" => "Design",

        _                              => OtherType
    };

    /// <summary>
    /// フルパスからドキュメント種別を判定
    /// </summary>
    public static string DetectFromPath(string filePath)
        => Detect(Path.GetExtension(filePath));
}
