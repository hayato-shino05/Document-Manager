namespace StudyDocumentManager.Services;

public sealed class UndoService : IUndoService
{
    private const int MaxEntries = 10;

    private readonly object _gate = new();
    private readonly List<UndoEntry> _entries = [];

    public event Action? StackChanged;

    public bool CanUndo
    {
        get { lock (_gate) return _entries.Count > 0; }
    }

    public void Push(UndoEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
            while (_entries.Count > MaxEntries)
            {
                _entries.RemoveAt(FindEvictIndex());
            }
        }
        StackChanged?.Invoke();
    }

    // マージ スナップショットはマージ前の状態を保持するため、その Undo は
    // 以降に適用された変更もすべて取り消す。保持中のマージより新しいエントリを
    // 削除すると、それらの変更を黙って失うことになる。したがって削除してよいのは
    // 最新のマージより古いエントリだけである。該当エントリが存在しない場合
    // （マージが最下段にある場合）は、最も古いエントリへフォールバックする。
    private int FindEvictIndex()
    {
        var newestMergeIndex = _entries.FindLastIndex(candidate => candidate.Merge is not null);
        for (var index = 0; index < newestMergeIndex; index++)
        {
            if (_entries[index].Merge is null)
                return index;
        }

        return 0;
    }

    public UndoEntry? Peek()
    {
        lock (_gate)
            return _entries.Count > 0 ? _entries[^1] : null;
    }

    public UndoEntry? Pop()
    {
        UndoEntry? entry;
        lock (_gate)
        {
            if (_entries.Count == 0)
                return null;

            entry = _entries[^1];
            _entries.RemoveAt(_entries.Count - 1);
        }
        StackChanged?.Invoke();
        return entry;
    }

    public void Clear()
    {
        lock (_gate)
        {
            if (_entries.Count == 0)
                return;
            _entries.Clear();
        }
        StackChanged?.Invoke();
    }
}
