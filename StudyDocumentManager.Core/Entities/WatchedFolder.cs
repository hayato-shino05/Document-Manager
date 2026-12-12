using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace StudyDocumentManager.Core.Entities;

/// <summary>
/// アプリケーションが新しい文書を監視する、ユーザーが選択したフォルダー。
/// 監視処理はソースファイルを移動も削除もしない。検出したファイルを
/// インポート受信箱のエントリとして記録し、確認を後回しにするだけ。
/// </summary>
public sealed class WatchedFolder : INotifyPropertyChanged
{
    public int Id { get; set; }
    public string FolderPath { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
    public bool IncludeSubdirectories { get; set; }
    public DateTime CreatedAt { get; set; }

    // スキャン完了時刻はバインド済みの一覧に表示されるため、DB 書き込みだけでなく
    // エンティティの変更通知も必要（画面を開いたまま値が更新される）。
    private DateTime? _lastScanAt;
    public DateTime? LastScanAt
    {
        get => _lastScanAt;
        set
        {
            if (_lastScanAt == value) return;
            _lastScanAt = value;
            OnPropertyChanged();
        }
    }

    // 実行時の一時状態（永続化しない）。アイテムがバインドされた後に
    // モデルが状態やエラーを変えても UI が更新されるように、変更通知する。
    private WatcherStatus _watcherStatus = WatcherStatus.Unknown;
    public WatcherStatus WatcherStatus
    {
        get => _watcherStatus;
        set
        {
            if (_watcherStatus == value) return;
            _watcherStatus = value;
            OnPropertyChanged();
        }
    }

    private string? _watcherError;
    public string? WatcherError
    {
        get => _watcherError;
        set
        {
            if (_watcherError == value) return;
            _watcherError = value;
            OnPropertyChanged();
        }
    }

    // ローカライズ済みエラーのキー（描画済み文字列ではない）。UI の言語が
    // 変わったときに表示テキストを再計算できるようにする。
    private string? _watcherErrorKey;
    public string? WatcherErrorKey
    {
        get => _watcherErrorKey;
        set
        {
            if (_watcherErrorKey == value) return;
            _watcherErrorKey = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    /// <summary>
    /// <see cref="WatcherStatus"/> の変更を再通知し、それにバインドされた値コンバータ
    /// （ローカライズされた状態ラベルなど）が言語切り替え後に再評価されるようにする。
    /// </summary>
    public void NotifyWatcherStatusChanged() => OnPropertyChanged(nameof(WatcherStatus));
}
