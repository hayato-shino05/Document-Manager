namespace StudyDocumentManager.Core.Entities;

/// <summary>
/// How a document file path collides with the partial unique index on
/// <c>documents.file_path</c>. Soft-deleted rows keep their path reserved for
/// restore, so <see cref="DuplicateInBin"/> needs a different message than
/// <see cref="DuplicateActive"/>.
/// </summary>
public enum DocumentPathConflict
{
    Ok,
    DuplicateActive,
    DuplicateInBin
}
