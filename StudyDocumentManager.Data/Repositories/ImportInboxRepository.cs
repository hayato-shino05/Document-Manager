using System;
using System.Globalization;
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
            // 既存行（状態、メタデータ、失敗、重複候補、DocumentId）を保持する。
            // 再スキャンで処理済み・保留・失敗のエントリを Pending に戻してはならない。
            // 新しい Pending 行は真に新しいソースか、明示的な再試行でのみ作る。
            item.Id = id;
            return id;
        }

        try
        {
            return db.InsertImportInboxItem(item);
        }
        catch (SqliteException exception) when (exception.SqliteExtendedErrorCode == 2067)
        {
            // 検索とこの insert の間に、別の書き込み（監視処理と一括インポート）が同じ
            // ソースを挿入した。ユニークインデックスによる競合をそのファイルの
            // DatabaseError に変えず、その行を返す。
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
    /// 検証と書き込みは 1 文の条件付き UPDATE で行い、read と write の間の
    /// 競合で古い状態が新しい結果を上書きしないようにする。
    /// </summary>
    public bool UpdateState(int id, ImportInboxState state, string? failureCode = null, ImportInboxState? expectedState = null)
    {
        // 読み取りと条件付き書き込みの間に別の書き込みが行を動かした場合は再試行する。
        // 読み直した状態で遷移を再検証する。
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var current = db.GetImportInboxItem(id);
            if (current is null || !ImportInboxStateMachine.CanTransition(current.State, state))
                return false;
            if (expectedState is not null && current.State != expectedState)
                return false;
            if (db.UpdateImportInboxState(id, state, failureCode, current.State))
                return true;
        }

        return false;
    }

    public int BulkEditMetadata(IReadOnlyList<int> documentIds, BulkEditChanges changes)
        => db.BulkEditMetadata(documentIds.ToList(), changes).Succeeded;

    /// <summary>
    /// 処理済み・保留・失敗の行のうち、<paramref name="retention"/> より古いものを削除する。
    /// Pending（未処理）はユーザが解決すべき仕事なので対象外。Processed は行そのものが
    /// tombstone で、削除すると次回のキャッチアップ スキャンが同じソースを再び Pending
    /// として追加してしまうため残す。定期実行はアプリ起動のバックグラウンド処理
    /// （EnsureFreshBackup と同じ場所）から呼ぶ。
    /// </summary>
    public int PurgeOldRows(TimeSpan retention)
    {
        // updated_at は SQLite の固定グレゴリオ暦テキスト。アンビエントなカルチャーだと
        // 仏暦やヒジュラ暦の年を書き出し、全削除または全件残存になってしまう。
        // cutoff も書き込み側と同じ SQLite の localtime で計算し、C# の時計と混在させない。
        var retentionModifier = $"-{retention.TotalDays.ToString(CultureInfo.InvariantCulture)} days";
        using var conn = db.OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "DELETE FROM import_inbox WHERE state IN ('Held','Failed') AND updated_at < datetime('now','localtime', @retention)";
        cmd.Parameters.AddWithValue("@retention", retentionModifier);
        return cmd.ExecuteNonQuery();
    }
}
