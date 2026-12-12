using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Timers;
using StudyDocumentManager.Core.Entities;
using StudyDocumentManager.Core.Interfaces;
using StudyDocumentManager.Core.Services;

namespace StudyDocumentManager.Services;

/// <summary>
/// バインド済みの <see cref="WatchedFolder"/> を UI スレッド上で更新するための
/// 任意インターフェース。フォルダ監視サービスはこのインターフェース経由で
/// スキャン完了時刻を受け取り、エンティティの変更通知を発火させる。
/// テスト用の偽ウォッチャはこのインターフェースを実装しなくてよい。
/// </summary>
public interface IBackgroundScanWatcher
{
    /// <summary>スキャン完了時刻（DB 書き込みに成功した場合のみ発火）。</summary>
    event EventHandler<DateTime>? ScanCompleted;

    /// <summary>アダプタを開始し、キャッチアップ スキャンをバックグラウンドで実行する。</summary>
    void StartScanInBackground();
}

/// <summary>
/// 設定された 1 フォルダを監視し、新しく見つかったファイルを Import Inbox へ
/// Pending として引き渡す。元ファイルの移動・削除は行わない。検出はデバウンス・
/// 統合され、デバウンス窓内の連続変更イベントはパスごとに 1 回の投入にまとまり、
/// inbox リポジトリがソースパスで重複排除するため再スキャンも安全である。
/// </summary>
public sealed class WatchedFolderWatcher : IWatchedFolderWatcher, IBackgroundScanWatcher
{
    private readonly WatchedFolder _config;
    private readonly IImportInboxRepository _inbox;
    private readonly IWatchedFolderRepository _folders;
    private readonly IFileSystemWatcherAdapterFactory _adapterFactory;
    private readonly ILog _log;
    private readonly TimeSpan _debounce;

    // 1 バッチあたりの投入上限。巨大なフォルダ（数千ファイル）で inbox が一度に
    // 埋まらないようフラッシュを分割する。ScanNow は残りを自動で続けて処理する。
    public const int ScanBatchLimit = 500;

    private IFileSystemWatcherAdapter? _adapter;
    private System.Timers.Timer? _timer;
    private readonly HashSet<string> _buffer = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _failedPaths = new();
    private readonly object _sync = new();
    private readonly object _failSync = new();
    // キャッチアップ スキャンは 1 フォルダにつき 1 本だけ走らせる。開始時に走らせた
    // スキャンが終わる前に次のスキャンが入ると、同じファイルを二重に列挙して
    // 無駄な DB 読み取りが発生するため。
    private int _scanInFlight;
    // Start/Stop 遷移全体を直列化する。これにより 2 回目の Start が重複したアダプタを
    // 生成する（最初のものをリークする）ことや、並行する Stop が IsRunning==false を
    // 見た直後に Start が実行中のウォッチャを公開するのを防ぐ。タイマの Elapsed コールバックも
    // このロックを取得するため、先に始まった Stop は（世代を進め、アダプタを破棄してからでないと）
    // コールバックを実行できず、Stop 前に発火したキュー済みコールバックが停止後に状態を
    // 変更することはない。
    private readonly object _lifecycle = new();
    // Start ごと、および Stop ごとにインクリメントする。これにより Stop 完了前にすでに
    // ディスパッチされていたタイマコールバックは、自分が古いことを検出して処理をスキップできる。
    private int _generation;
    // 終端フラグ。設定は Dispose のみ。Stop() は可逆（後で Start できる）であるため _disposed はセットしない。
    private bool _disposed;

    public bool IsRunning { get; private set; }

    public IReadOnlyList<string> FailedPaths
    {
        get { lock (_failSync) return new List<string>(_failedPaths); }
    }

    public event EventHandler? AdapterError;

    /// <summary>
    /// スキャン完了後に発火する。<see cref="ScanCompleted"/> はスキャン時刻を渡し、
    /// バインド済みのエンティティを UI 側で更新できるようにする（DB の last_scan_at
    /// を書くだけでは画面の「最終スキャン」列が更新されない）。
    /// </summary>
    public event EventHandler<DateTime>? ScanCompleted;

    public WatchedFolderWatcher(
        WatchedFolder config,
        IImportInboxRepository inbox,
        IWatchedFolderRepository folders,
        IFileSystemWatcherAdapterFactory adapterFactory,
        ILog log,
        TimeSpan? debounce = null)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        _folders = folders ?? throw new ArgumentNullException(nameof(folders));
        _adapterFactory = adapterFactory ?? throw new ArgumentNullException(nameof(adapterFactory));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _debounce = debounce ?? TimeSpan.FromMilliseconds(800);
    }

    public void Start() => StartCore(deferCatchUpScan: false);

    /// <summary>
    /// アダプタの開始だけを同期で行い、初回キャッチアップ スキャンをバックグラウンドで
    /// 実行する。UI スレッドからフォルダを追加した直後に数千ファイルを列挙・DB 投入して
    /// フリーズするのを防ぐ。ユニット テストは <see cref="Start"/> の同期挙動を前提に
    /// しているため、本メソッドは本番の起動経路（FolderWatchService）だけが使う。
    /// </summary>
    public void StartScanInBackground() => StartCore(deferCatchUpScan: true);

    private void StartCore(bool deferCatchUpScan)
    {
        if (!_config.Enabled)
        {
            _log.Information($"Watched folder '{_config.FolderPath}' is disabled; watcher not started.");
            return;
        }
        if (!Directory.Exists(_config.FolderPath))
        {
            _log.Warning($"Watched folder '{_config.FolderPath}' does not exist; watcher not started.");
            return;
        }

        // 開始遷移全体は _lifecycle で直列化される：アダプタ生成と実行状態の設定は、任意の
        // 並行する Start/Stop に対して原子的に行われる。そのため重複アダプタはリークせず、
        // 先に始まった Stop が常に勝つ。同じインスタンスでの再起動もサポートする：Stop() は
        // オブジェクトを破棄せず一時停止のみなので、新しい Start は実行状態をリセットし世代を
        // 進め、古いタイマコールバックを無効化して新しいタイマが正しい世代を観測する。
        // _disposed の判定もロック内で行う。Dispose が先に完了してからこの Start が実行された
        // 場合でも、ロック内の判定により破棄後のアダプタ生成・開始を確実に回避する。
        lock (_lifecycle)
        {
            if (_disposed)
                return;
            if (IsRunning)
                return;

            IFileSystemWatcherAdapter? adapter = null;
            try
            {
                adapter = _adapterFactory.Create(_config.FolderPath, _config.IncludeSubdirectories);
                adapter.FileCreated += OnFileCreated;
                adapter.WatcherError += OnAdapterError;
                // Create はブロックする可能性があり、その間に並行する Dispose が _disposed を
                // セットしてロック待ちになることがある。生成後に再判定し、破棄後にアダプタを
                // 開始・公開しないよう、生成済みのアダプタを破棄して戻る。
                if (_disposed)
                {
                    adapter.Dispose();
                    return;
                }
                adapter.Start();
            }
            catch (Exception ex)
            {
                _log.Error($"Failed to start watcher for '{_config.FolderPath}'.", ex);
                adapter?.Dispose();
                return;
            }

            var timer = new System.Timers.Timer(_debounce.TotalMilliseconds) { AutoReset = false };
            var gen = Interlocked.Increment(ref _generation);
            // このコールバックは Stop 実行前にすでにスレッドプールへキューされている可能性がある。
            // OnTimerElapsed は _lifecycle を取得し世代を照合するため、古いコールバックは
            // ウォッチャ停止後に状態を変更できない。
            timer.Elapsed += (_, _) => OnTimerElapsed(gen);
            timer.Start();

            lock (_sync)
            {
                _adapter = adapter;
                _timer = timer;
                _buffer.Clear();
                IsRunning = true;
            }

            // 単一ユーザフォルダの上限付きスキャン。同期 Start はテスト用にこの場で実行する。
            // 本番経路（StartScanInBackground）は初回スキャンをスレッドプールへ逃がし、
            // 呼び出し元（UI スレッド）をブロックしない。
            if (!deferCatchUpScan)
                RunScan(gen);
            else
                _ = Task.Run(() => RunCatchUpScan(gen));
        }
    }

    private void RunScan(int generation)
    {
        // 1 フォルダ 1 スキャンに制限する。実行中のスキャンがあれば新規はスキップする
        // （次回の起動時／再スキャンで回収される）。
        if (Interlocked.CompareExchange(ref _scanInFlight, 1, 0) != 0)
            return;
        try
        {
            ScanCore(generation);
        }
        finally
        {
            Interlocked.Exchange(ref _scanInFlight, 0);
        }
    }

    /// <summary>
    /// バックグラウンド キャッチアップ スキャン。開始後に Stop/Dispose された場合は
    /// 世代不一致でスキップし、停止済みウォッチャが inbox を埋め続けないようにする。
    /// </summary>
    private void RunCatchUpScan(int generation)
    {
        if (Interlocked.CompareExchange(ref _scanInFlight, 1, 0) != 0)
            return;
        try
        {
            if (_disposed || Volatile.Read(ref _generation) != generation)
                return;
            ScanCore(generation);
        }
        finally
        {
            Interlocked.Exchange(ref _scanInFlight, 0);
        }
    }

    /// <summary>
    /// バッファされた変更のデバウンス処理を実行する。_lifecycle で排他し、Stop() と互斥とする。
    /// 先に始まった Stop は（世代を進め、アダプタを破棄してからでないと）このコールバックを
    /// 実行できないため、Stop 前に発火したキュー済みコールバックが停止後にインボックスや
    /// フォルダ状態を変更することはない。
    /// </summary>
    internal void OnTimerElapsed(int generation)
    {
        lock (_lifecycle)
        {
            if (generation == _generation && !_disposed)
                ProcessBufferedChanges();
        }
    }

    internal int CurrentGeneration => _generation;

    internal WatcherStatus CurrentStatus => _config.WatcherStatus;

    private void OnFileCreated(object? sender, FileSystemWatcherActivityEventArgs e) => BufferPath(e.FullPath);

    /// <summary>
    /// パスが設定ルート（サブフォルダ監視時はその配下）内にあるかを判定する。
    /// ルート外のパスは投入しない。ソースの移動・削除は行わず、安全性を維持する。
    /// </summary>
    private bool IsWithinRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;
        try
        {
            var root = Path.GetFullPath(_config.FolderPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var full = Path.GetFullPath(path);
            if (full.Length <= root.Length)
                return false;
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                return false;
            var sep = full[root.Length];
            if (sep != Path.DirectorySeparatorChar && sep != Path.AltDirectorySeparatorChar)
                return false;
            if (!_config.IncludeSubdirectories)
            {
                var sub = full[(root.Length + 1)..];
                if (sub.IndexOf(Path.DirectorySeparatorChar) >= 0 ||
                    sub.IndexOf(Path.AltDirectorySeparatorChar) >= 0)
                    return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            _log.Warning($"Watched folder could not resolve path '{path}'.", ex);
            return false;
        }
    }

    private void BufferPath(string path)
    {
        if (_disposed || string.IsNullOrWhiteSpace(path))
            return;
        // 設定ルート外のパスは投入しない（ソースの移動・削除は行わず安全性を維持する）。
        if (!IsWithinRoot(path))
            return;
        // 書き込み中の一時ファイル（~$ ロック、.tmp、ダウンロード断片）と、取り込み
        // 対象外の拡張子はスキャンと同じ判定で除外する（ドラッグ&ドロップと同一ポリシー）。
        // 作成イベントは書き込み完了前にも発火するため、ここでも防ぐ。
        if (!FileTypeDetector.IsSupportedDocument(path))
            return;
        // ロック内でタイマを取得する。これにより並行する Stop() が _timer を破棄・null 化しても、
        // null やすでに破棄されたタイマを参照する（以前は NRE / ObjectDisposedException を投げていた）
        // ことがない。
        System.Timers.Timer? timer;
        lock (_sync)
        {
            _buffer.Add(path);
            timer = _timer;
        }
        if (timer is null)
            return;
        try
        {
            timer.Stop();
            timer.Start();
        }
        catch (ObjectDisposedException)
        {
            // Stop() と競合した。ウォッチャは停止中のため再開は不要。
        }
    }

    /// <summary>
    /// バッファされたパスを Import Inbox へ Pending として投入する。ロック中/不在/権限不足の
    /// ファイルに対して安全：各失敗は後で再試行するために記録され、残りのバッチを中断せずに
    /// ログ出力される。
    /// </summary>
    public void ProcessBufferedChanges()
    {
        // 破棄後のみブロックする。手動 ScanNow は停止中でも投入する契約を維持する。
        if (!FlushBufferedPaths(generation: null))
            return;
        RecordScanAndNotify();
    }

    // スキャンの世代が古い（Stop/再 Start 済み）か、破棄済みなら true。
    // 手動スキャン（generation == null）は停止中でも実行する契約のため _disposed のみ見る。
    private bool IsScanStale(int? generation)
        => _disposed || (generation is int expected && Volatile.Read(ref _generation) != expected);

    // バッファをインボックスへ流す。入力パス 1 件ごとに世代を再確認するため、
    // Stop() 後に残りのバッチが enqueue され続けることはない。
    private bool FlushBufferedPaths(int? generation)
    {
        if (IsScanStale(generation))
            return false;
        List<string> paths;
        lock (_sync)
        {
            if (IsScanStale(generation))
                return false;
            paths = new List<string>(_buffer);
            _buffer.Clear();
        }

        foreach (var path in paths)
        {
            if (IsScanStale(generation))
                return false;
            // 防御層：バッファ内にもルート外パスが混ざらないよう再確認。
            if (!IsWithinRoot(path))
                continue;
            try
            {
                if (!File.Exists(path))
                    continue;
                _inbox.Add(new ImportInboxItem
                {
                    SourcePath = path,
                    DisplayName = Path.GetFileName(path),
                    State = ImportInboxState.Pending
                });
            }
            catch (IOException ex)
            {
                _log.Warning($"Watched folder could not read '{path}'.", ex);
                RecordFailed(path);
            }
            catch (UnauthorizedAccessException ex)
            {
                _log.Warning($"Watched folder access denied for '{path}'.", ex);
                RecordFailed(path);
            }
            catch (Exception ex)
            {
                _log.Error($"Watched folder failed to enqueue '{path}'.", ex);
                RecordFailed(path);
            }
        }
        return true;
    }

    // DB への記録に成功したときだけ完了を通知する。記録できていないのに UI の
    // 「最終スキャン」列だけ進むと、リロード時に巻き戻って見えるため。
    private void RecordScanAndNotify()
    {
        var scannedAt = DateTime.Now;
        var persisted = false;
        try
        {
            persisted = _folders.RecordScan(_config.Id, scannedAt);
        }
        catch (Exception ex)
        {
            _log.Warning("Failed to record watched folder scan time.", ex);
        }
        if (!persisted)
            return;
        // スキャンはバックグラウンド スレッドで走るため、エンティティの更新は
        // 購読側（FolderWatchService）が UI スレッドへマーシャルして行う。
        ScanCompleted?.Invoke(this, scannedAt);
    }

    /// <summary>
    /// 設定フォルダの一回限りの手動スキャン。見つかったファイルをすべて引き渡す。
    /// 停止中でも投入する契約のため世代ゲートは使わない（_disposed のみ）。
    /// </summary>
    public void ScanNow() => ScanCore(generation: null);

    /// <summary>
    /// 設定フォルダを走査して見つかったファイルをバッチ単位で引き渡す。
    /// <see cref="ScanBatchLimit"/> 件ごとにフラッシュし、残りがあれば継続する
    /// （以前は 500 件で打ち切られ、以降のファイルが永久に回収されなかった）。
    /// 世代指定時は Stop/再 Start 後の継続バッチを投入しない。
    /// </summary>
    private void ScanCore(int? generation)
    {
        if (!Directory.Exists(_config.FolderPath))
            return;

        var option = _config.IncludeSubdirectories ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var scanned = 0;
        try
        {
            // EnumerateFiles は遅延評価なので、毎回先頭から数え直さずバッチ境界で
            // フラッシュしながら列挙を継続できる。
            foreach (var file in Directory.EnumerateFiles(_config.FolderPath, "*", option))
            {
                if (IsScanStale(generation))
                    return;
                if (!FileTypeDetector.IsSupportedDocument(file))
                    continue;
                BufferPath(file);
                if (++scanned < ScanBatchLimit)
                    continue;

                scanned = 0;
                if (!FlushBufferedPaths(generation))
                    return;
            }
        }
        catch (Exception ex)
        {
            _log.Warning($"Watched folder scan failed for '{_config.FolderPath}'.", ex);
            // 列挙が途中で失敗しても、それまでにバッファへ入った分は投入する
            // （ユーザのファイルを黙って捨てない）。
        }

        if (!FlushBufferedPaths(generation))
            return;
        if (IsScanStale(generation))
            return;
        // 手動スキャンは常に、自動スキャンは世代が有効なときだけ完了を記録する。
        RecordScanAndNotify();
    }

    private void OnAdapterError(object? sender, FileSystemWatcherErrorEventArgs e)
    {
        _log.Error($"Watcher error for '{_config.FolderPath}'.", e.Exception);
        AdapterError?.Invoke(this, EventArgs.Empty);
    }

    private void RecordFailed(string path)
    {
        lock (_failSync)
        {
            if (!_failedPaths.Contains(path))
                _failedPaths.Add(path);
        }
    }

    /// <summary>
    /// 過去に失敗したパスを再度投入を試みる。成功したパスは失敗リストから削除する。
    /// それでも失敗するパス（ロック中/不在/権限不足/その他）は、後で再試行できるよう保持し、
    /// 失敗はログに記録される（飲み込まない）。フォルダ状態は未処理の失敗が残っているかを反映する。
    /// </summary>
    public void RetryEnqueues()
    {
        // 破棄後のみブロックする。手動リトライは停止中でも再試行する契約を維持する。
        if (_disposed)
            return;

        List<string> paths;
        lock (_failSync)
        {
            paths = new List<string>(_failedPaths);
        }
        if (paths.Count == 0)
            return;

        var stillFailing = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (!File.Exists(path))
                {
                    // 元ファイルが消えたため、このパスの再試行は不要。
                    _log.Information($"Watched folder retry skipped missing file '{path}'.");
                    lock (_failSync) _failedPaths.Remove(path);
                    continue;
                }
                _inbox.Add(new ImportInboxItem
                {
                    SourcePath = path,
                    DisplayName = Path.GetFileName(path),
                    State = ImportInboxState.Pending
                });
                lock (_failSync) _failedPaths.Remove(path);
            }
            catch (Exception ex)
            {
                // 失敗をログに記録し、パスを保持する。これにより後続の再試行で再投入を
                // 試せるようにし、ユーザのファイルを黙って破棄しない。
                _log.Error($"Watched folder retry failed for '{path}'.", ex);
                stillFailing.Add(path);
                lock (_failSync)
                {
                    if (!_failedPaths.Contains(path))
                        _failedPaths.Add(path);
                }
            }
        }

        if (stillFailing.Count > 0)
        {
            _config.WatcherStatus = WatcherStatus.Error;
        }
        else
        {
            _config.WatcherStatus = IsRunning ? WatcherStatus.Running : WatcherStatus.Stopped;
            _config.WatcherError = null;
            _config.WatcherErrorKey = null;
        }

        var scannedAt = DateTime.Now;
        var persisted = false;
        try
        {
            persisted = _folders.RecordScan(_config.Id, scannedAt);
        }
        catch (Exception ex)
        {
            _log.Warning("Failed to record watched folder scan time.", ex);
        }
        if (persisted)
            ScanCompleted?.Invoke(this, scannedAt);
    }

    public void Stop()
    {
        System.Timers.Timer? timer;
        IFileSystemWatcherAdapter? adapter;
        lock (_lifecycle)
        {
            if (!IsRunning)
                return;
            // 保留中のタイマコールバックを無効化：以前の世代を持つキュー済みコールバックは不一致を
            // 検出して処理をスキップする。ここでは _disposed をセットしない — Stop は可逆であり、
            // 後で Start で再実行できる。
            Interlocked.Increment(ref _generation);
            lock (_sync)
            {
                timer = _timer;
                _timer = null;
                adapter = _adapter;
                _adapter = null;
                _buffer.Clear();
            }
            // 停止状態を先に確定する。以降の解体で例外が起きても IsRunning は false のままであり、
            // 後続の処理が残りのリソースをスキップしない。
            IsRunning = false;
        }
        // 各リソースを独立した try/catch で解体する。1 件が例外を投げても残りの解体は
        // 続行され、いずれかの失敗は安全なコンテキストのみをログに記録する。
        if (timer is not null)
        {
            try { timer.Stop(); }
            catch (Exception ex) { _log.Warning("Failed to stop watcher timer.", ex); }
            try { timer.Dispose(); }
            catch (Exception ex) { _log.Warning("Failed to dispose watcher timer.", ex); }
        }
        if (adapter is not null)
        {
            try { adapter.FileCreated -= OnFileCreated; }
            catch (Exception ex) { _log.Warning("Failed to detach watcher file events.", ex); }
            try { adapter.WatcherError -= OnAdapterError; }
            catch (Exception ex) { _log.Warning("Failed to detach watcher error events.", ex); }
            try { adapter.Stop(); }
            catch (Exception ex) { _log.Warning("Failed to stop watcher adapter.", ex); }
            try { adapter.Dispose(); }
            catch (Exception ex) { _log.Warning("Failed to dispose watcher adapter.", ex); }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Interlocked.Increment(ref _generation);
        Stop();
        GC.SuppressFinalize(this);
    }
}
