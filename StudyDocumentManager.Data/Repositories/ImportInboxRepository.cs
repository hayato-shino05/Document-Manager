using System;
using Microsoft.Data.Sqlite;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Data.Helpers;

namespace StudyDocumentManager.Data.Repositories;

/// <summary>
/// Import inbox 行の許可された状態遷移。リポジトリの隣に置き、すべての書き込み経路が
/// 同じ表を使うようにする。処理済みの行を再試行が Held/Failed へ降格させる
/// （Processed → Held）ような遷移はここで拒否する。
/// </summary>
public static class ImportInboxStateMachine
{
    public static bool CanTransition(ImportInboxState from, ImportInboxState to)
    {
        // 同一状態への書き込みは冪等な再試行として許可する。
        if (from == to)
            return true;

        return from switch
        {
            ImportInboxState.Pending => to is ImportInboxState.Processed or ImportInboxState.Held
                or ImportInboxState.Failed or ImportInboxState.MissingMetadata or ImportInboxState.Ambiguous,
            ImportInboxState.Failed => to is ImportInboxState.Pending or ImportInboxState.Processed
                or ImportInboxState.Held or ImportInboxState.MissingMetadata or ImportInboxState.Ambiguous,
            // Held（重複）を再試行すると成功（Processed）・重複再検出（Held）・失敗（Failed）があり得る。
            ImportInboxState.Held => to is ImportInboxState.Pending or ImportInboxState.Processed
                or ImportInboxState.Failed,
            ImportInboxState.MissingMetadata or ImportInboxState.Ambiguous => to is ImportInboxState.Pending
                or ImportInboxState.Processed or ImportInboxState.Held or ImportInboxState.Failed,
            // Processed は終端。再処理は新しいソース行を必要とする。
            _ => false
        };
    }
}

public sealed class ImportInboxRepository(DatabaseHelper db) : IImportInboxRepository
{
    public static readonly TimeSpan DefaultRetention = TimeSpan.FromDays(30);

    public IReadOnlyList<ImportInboxItem> GetAll(bool includeProcessed = false) => db.GetImportInboxItems(includeProcessed);
    public ImportInboxItem? GetById(int id) => db.GetImportInboxItem(id);
    public int Add(ImportInboxItem item)
    {
        var existingId = db.FindImportInboxIdBySourcePath(item.SourcePath);
        if (existingId is int id)
        {
            // Preserve the existing row (state, metadata, failure, duplicate
            // candidate, DocumentId). A rescan must never reset a processed,
            // held, or failed entry back to Pending. New Pending rows are only
            // created for genuinely new sources, or via an explicit retry.
            item.Id = id;
            return id;
        }

        try
        {
            return db.InsertImportInboxItem(item);
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode == 2067)
        {
            // A concurrent writer (watcher vs batch import) inserted the same source
            // between the lookup and this insert. Return that row instead of letting
            // the unique index turn the race into a DatabaseError for the file.
            var racedId = db.FindImportInboxIdBySourcePath(item.SourcePath)
                ?? throw new InvalidOperationException(
                    $"Import inbox row for '{item.SourcePath}' disappeared after a unique constraint conflict.",
                    exception);
            item.Id = racedId;
            return racedId;
        }
    }
    public bool Update(ImportInboxItem item) => db.UpdateImportInboxItem(item);

    /// <summary>
    /// 状態遷移を検証してから書き込む。既存行が存在しない、または遷移が許可表に
    /// ない場合は false を返し、行を書き換えない（Processed を Held へ降格させない）。
    /// </summary>
    public bool UpdateState(int id, ImportInboxState state, string? failureCode = null)
    {
        var current = db.GetImportInboxItem(id);
        if (current is null || !ImportInboxStateMachine.CanTransition(current.State, state))
            return false;
        return db.UpdateImportInboxState(id, state, failureCode);
    }

    public int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes)
        => db.BulkEditMetadata(documentIds.ToList(), changes).Succeeded;

    /// <summary>
    /// 処理済み・保留・失敗の行のうち、<paramref name="retention"/> より古いものを削除する。
    /// Pending（未処理）はユーザが解決すべき仕事なので対象外。定期実行は
    /// アプリ起動のバックグラウンド処理（EnsureFreshBackup と同じ場所）から呼ぶ。
    /// </summary>
    public int PurgeOldRows(TimeSpan retention)
    {
        var cutoff = DateTime.Now - retention;
        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "DELETE FROM import_inbox WHERE state IN ('Processed','Held','Failed') AND updated_at < @cutoff";
        cmd.Parameters.AddWithValue("@cutoff", cutoff.ToString("yyyy-MM-dd HH:mm:ss"));
        return cmd.ExecuteNonQuery();
    }
}
