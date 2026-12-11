namespace StudyDocumentManager.Data.Helpers;

/// <summary>
/// Thrown when a database restore fails after the live file was already replaced and the
/// rollback swap also fails. The live database may be half swapped; the pre-restore copy is
/// kept at <see cref="RollbackCopyPath"/> so the caller can restore it manually.
/// </summary>
public sealed class DatabaseRestoreRollbackFailedException : Exception
{
    public DatabaseRestoreRollbackFailedException(string message, Exception innerException, string rollbackCopyPath)
        : base(message, innerException)
        => RollbackCopyPath = rollbackCopyPath;

    public string RollbackCopyPath { get; }
}
