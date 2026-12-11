using StudyDocumentManager.Core.Entities;

namespace StudyDocumentManager.Core.Interfaces;

public interface IImportInboxRepository
{
    IReadOnlyList<ImportInboxItem> GetAll(bool includeProcessed = false);
    ImportInboxItem? GetById(int id);
    int Add(ImportInboxItem item);
    bool Update(ImportInboxItem item);
    bool UpdateState(int id, ImportInboxState state, string? failureCode = null);
    int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes);

    /// <summary>
    /// 処理済み・保留・失敗の行のうち、保持期間を過ぎたものを削除する。実装しない
    /// （テスト用フェイク等）場合は何もしない default 実装を提供する。
    /// </summary>
    int PurgeOldRows(TimeSpan retention) => 0;
}
