using System.Diagnostics;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;

namespace StudyDocumentManager.Services;

/// <summary>
/// 本番用の <see cref="ILog"/> 実装。警告とエラーは crash.log へ永続化し、
/// ウォッチャ／バックアップ／アナリティクスの失敗をアプリ終了後も追跡できるようにする。
/// 情報レベルはファイルを小さく保つためトレース出力のみとする。
/// </summary>
public sealed class CrashLog : ILog
{
    public void Information(string message) => Trace.TraceInformation(message);

    public void Warning(string message, Exception? exception = null)
        => CrashLogger.Log("warning", Format(message, exception));

    public void Error(string message, Exception? exception = null)
        => CrashLogger.Log("error", Format(message, exception));

    private static string Format(string message, Exception? exception)
        => exception is null ? message : $"{message} {CrashLogger.Describe(exception)}";
}
