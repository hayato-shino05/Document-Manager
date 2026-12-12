using System;
using System.Collections.Generic;
using System.IO;
using StudyDocumentManager.Core.Interfaces;

namespace StudyDocumentManager.Services;

public sealed class FileSystemWatcherAdapter : IFileSystemWatcherAdapter
{
    // OS は 1 回の保存やリネームでも Changed/Renamed を続けて発火する。
    // 同一パスに対する短時間の連続通知は 1 回に間引く。
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMilliseconds(500);

    private readonly FileSystemWatcher _inner;
    private readonly Dictionary<string, DateTime> _lastEmitted = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public event EventHandler<FileSystemWatcherActivityEventArgs>? FileCreated;
    public event EventHandler<FileSystemWatcherErrorEventArgs>? WatcherError;

    public string FolderPath { get; }
    public bool IncludeSubdirectories { get; }

    public bool EnableRaisingEvents
    {
        get => _inner.EnableRaisingEvents;
        set => _inner.EnableRaisingEvents = value;
    }

    public FileSystemWatcherAdapter(string folderPath, bool includeSubdirectories)
    {
        FolderPath = folderPath;
        IncludeSubdirectories = includeSubdirectories;
        _inner = new FileSystemWatcher(folderPath)
        {
            IncludeSubdirectories = includeSubdirectories,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite,
            Filter = "*"
        };
        _inner.Created += OnCreated;
        _inner.Changed += OnChanged;
        _inner.Renamed += OnRenamed;
        _inner.Error += OnError;
    }

    private void OnCreated(object sender, FileSystemEventArgs e) => EmitIfNotDuplicate(e.FullPath);

    private void OnChanged(object sender, FileSystemEventArgs e) => EmitIfNotDuplicate(e.FullPath);

    private void OnRenamed(object sender, RenamedEventArgs e) => EmitIfNotDuplicate(e.FullPath);

    private void EmitIfNotDuplicate(string fullPath)
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            if (_lastEmitted.TryGetValue(fullPath, out var last) && now - last < DuplicateWindow)
                return;
            _lastEmitted[fullPath] = now;
        }

        FileCreated?.Invoke(this, new FileSystemWatcherActivityEventArgs { FullPath = fullPath });
    }

    private void OnError(object sender, ErrorEventArgs e)
        => WatcherError?.Invoke(this, new FileSystemWatcherErrorEventArgs { Exception = e.GetException() });

    public void Start() => _inner.EnableRaisingEvents = true;
    public void Stop() => _inner.EnableRaisingEvents = false;

    public void Dispose()
    {
        _inner.Created -= OnCreated;
        _inner.Changed -= OnChanged;
        _inner.Renamed -= OnRenamed;
        _inner.Error -= OnError;
        _inner.Dispose();
    }
}
