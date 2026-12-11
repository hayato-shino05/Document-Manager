namespace StudyDocumentManager.Data.Helpers;

/// <summary>
/// 稼働中ファイルの置き換え後にデータベース復元が失敗し、さらにロールバックの
/// 入れ替えも失敗した場合にスローされる。稼働中DBは中途半端な状態の可能性があるため、
/// 復元前のコピーを <see cref="RollbackCopyPath"/> に残し、呼び出し元が手動で復元できるようにする。
/// </summary>
public sealed class DatabaseRestoreRollbackFailedException : Exception
{
    public DatabaseRestoreRollbackFailedException(string message, Exception innerException, string rollbackCopyPath)
        : base(message, innerException)
        => RollbackCopyPath = rollbackCopyPath;

    public string RollbackCopyPath { get; }
}
