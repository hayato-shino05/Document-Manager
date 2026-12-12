using StudyDocumentManager.Core.Entities;

namespace StudyDocumentManager.Core.Interfaces;

public interface IImportInboxRepository
{
    IReadOnlyList<ImportInboxItem> GetAll(bool includeProcessed = false);
    ImportInboxItem? GetById(int id);
    int Add(ImportInboxItem item);

    /// <summary>
    /// メタデータのみを永続化する。状態は必ず <see cref="UpdateState"/> を経由すること。
    /// ここで古い状態を書き込むと遷移表を迂回してしまう。
    /// </summary>
    bool Update(ImportInboxItem item);

    /// <summary>
    /// 現在の行状態に対して遷移をアトミックに適用する。
    /// <paramref name="expectedState"/> を指定すると、その状態であることも書き込み条件に
    /// 含めるため、古い呼び出し元が新しい結果を上書きできない。
    /// </summary>
    bool UpdateState(int id, ImportInboxState state, string? failureCode = null, ImportInboxState? expectedState = null);
    int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes);

    /// <summary>
    /// 処理済み・保留・失敗の行のうち、保持期間を過ぎたものを削除する。実装しない
    /// （テスト用フェイク等）場合は何もしない default 実装を提供する。
    /// </summary>
    int PurgeOldRows(TimeSpan retention) => 0;
}
