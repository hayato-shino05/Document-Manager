namespace StudyDocumentManager.Core.Entities;

/// <summary>
/// 文書のファイルパスが <c>documents.file_path</c> の部分ユニークインデックスと
/// どう衝突するかを表す。論理削除済みの行も復元用にパスを予約したままなので、
/// <see cref="DuplicateInBin"/> は <see cref="DuplicateActive"/> と別のメッセージが必要になる。
/// </summary>
public enum DocumentPathConflict
{
    Ok,
    DuplicateActive,
    DuplicateInBin
}
