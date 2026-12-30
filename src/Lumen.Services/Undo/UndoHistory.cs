namespace Lumen.Services.Undo;

/// <summary>
/// Undo and redo stacks of light changes. Stores and returns entries only; never talks to bulbs.
/// </summary>
public sealed class UndoHistory
{
    public const int Capacity = 50;

    private readonly List<UndoEntry> _undo = [];
    private readonly List<UndoEntry> _redo = [];

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public int UndoCount => _undo.Count;
    public int RedoCount => _redo.Count;

    /// <summary>Records a new change, drops the oldest when over <see cref="Capacity"/>, and clears redo.</summary>
    public void Record(UndoEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _undo.Add(entry);
        if (_undo.Count > Capacity)
            _undo.RemoveAt(0);
        _redo.Clear();
    }

    /// <summary>Moves the latest change to redo and returns it, or null when there is nothing to undo.</summary>
    public UndoEntry? Undo()
    {
        if (_undo.Count == 0)
            return null;

        var entry = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(entry);
        return entry;
    }

    /// <summary>Moves the latest undone change back to undo and returns it, or null when there is nothing to redo.</summary>
    public UndoEntry? Redo()
    {
        if (_redo.Count == 0)
            return null;

        var entry = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(entry);
        return entry;
    }
}
