namespace H83Studio.Core.Undo;

/// <summary>
/// One undoable change: the state of an area before and after it, and a label for the buttons ("F12 → Z").
/// States are whole snapshots of the area (keymap, colours, saved macros), so undoing a step means writing
/// <see cref="Before"/> back through the normal write path, and redoing it means writing <see cref="After"/>.
/// </summary>
/// <param name="MergeKey">Steps with the same non-null key recorded close together are merged into one (live drags).</param>
/// <param name="At">When the step was recorded or last merged.</param>
public sealed record UndoStep<T>(string Label, T Before, T After, string? MergeKey, DateTime At);

/// <summary>
/// Undo/redo history of snapshot pairs, with labels and coalescing of rapid edits.
/// <para>
/// The stack never touches a device. The caller peeks <see cref="NextUndo"/>, writes its <c>Before</c> state through the
/// app's normal path, and only when the write succeeded calls <see cref="CompleteUndo"/> (likewise for redo). A failed
/// write therefore leaves the history unchanged.
/// </para>
/// <para>
/// Coalescing: <see cref="Record"/> merges into the newest step when both carry the same <c>MergeKey</c> and the newest
/// one is younger than the merge window (sliding: every merge restarts it). The merged step keeps the oldest
/// <c>Before</c> and takes the newest <c>After</c>; if they end up equal the step is dropped (the edit cancelled out).
/// Undo, redo and <see cref="Seal"/> stop the next record from merging.
/// </para>
/// </summary>
public sealed class UndoStack<T>
{
    private readonly List<UndoStep<T>> _undo = [];
    private readonly List<UndoStep<T>> _redo = [];
    private readonly IEqualityComparer<T> _same;
    private bool _sealed;

    /// <param name="capacity">Most steps kept; the oldest are dropped beyond it.</param>
    /// <param name="mergeWindow">How long after a step a same-key step still merges into it (default 2 s).</param>
    /// <param name="comparer">State equality: a record whose before equals its after is ignored.</param>
    public UndoStack(int capacity = 100, TimeSpan? mergeWindow = null, IEqualityComparer<T>? comparer = null)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
        MergeWindow = mergeWindow ?? TimeSpan.FromSeconds(2);
        _same = comparer ?? EqualityComparer<T>.Default;
    }

    public int Capacity { get; }
    public TimeSpan MergeWindow { get; }

    /// <summary>Raised whenever the history changes (to refresh buttons and tooltips).</summary>
    public event Action? Changed;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;
    public UndoStep<T>? NextUndo => _undo.Count > 0 ? _undo[^1] : null;
    public UndoStep<T>? NextRedo => _redo.Count > 0 ? _redo[^1] : null;

    /// <summary>
    /// Records a change that was already written. Returns false when nothing was recorded (before equals after, or the
    /// step merged into the previous one and cancelled it out). Any new record clears the redo history.
    /// </summary>
    public bool Record(string label, T before, T after, string? mergeKey = null, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        if (_same.Equals(before, after)) return false;
        _redo.Clear();
        if (!_sealed && mergeKey is not null && NextUndo is { } top && top.MergeKey == mergeKey && at - top.At <= MergeWindow && at >= top.At)
        {
            _undo.RemoveAt(_undo.Count - 1);
            bool kept = !_same.Equals(top.Before, after);
            if (kept) _undo.Add(new UndoStep<T>(label, top.Before, after, mergeKey, at));
            _sealed = false;
            Changed?.Invoke();
            return kept;
        }
        _undo.Add(new UndoStep<T>(label, before, after, mergeKey, at));
        if (_undo.Count > Capacity) _undo.RemoveAt(0);
        _sealed = false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>The newest step was undone (its Before was written): move it to the redo history.</summary>
    public void CompleteUndo()
    {
        if (_undo.Count == 0) throw new InvalidOperationException(L.T("No hay nada que deshacer.", "Nothing to undo."));
        _redo.Add(_undo[^1]);
        _undo.RemoveAt(_undo.Count - 1);
        _sealed = true;
        Changed?.Invoke();
    }

    /// <summary>The newest redo step was written again (its After): move it back to the undo history.</summary>
    public void CompleteRedo()
    {
        if (_redo.Count == 0) throw new InvalidOperationException(L.T("No hay nada que rehacer.", "Nothing to redo."));
        _undo.Add(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
        _sealed = true;
        Changed?.Invoke();
    }

    /// <summary>The next record starts a new step even if its merge key matches.</summary>
    public void Seal() => _sealed = true;

    public void Clear()
    {
        if (_undo.Count == 0 && _redo.Count == 0) return;
        _undo.Clear();
        _redo.Clear();
        _sealed = false;
        Changed?.Invoke();
    }
}
