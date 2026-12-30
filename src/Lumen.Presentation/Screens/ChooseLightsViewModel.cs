using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

public sealed partial class LightChoice(TileViewModel tile, ChooseLightsViewModel owner) : ObservableObject
{
    public TileViewModel Tile { get; } = tile;

    public bool IsPinned
    {
        get => owner.IsPinned(Tile.Id);
        set => owner.SetPinned(Tile.Id, value);
    }

    /// <summary>Home holds six, so the rest cannot be ticked once it is full.</summary>
    public bool CanChange => IsPinned || !owner.IsFull;

    internal void Refresh()
    {
        OnPropertyChanged(nameof(IsPinned));
        OnPropertyChanged(nameof(CanChange));
    }
}

/// <summary>The Choose pinned lights dialog. Nothing is kept until Done.</summary>
public sealed partial class ChooseLightsViewModel : ObservableObject
{
    private readonly Stack<IReadOnlyList<string>> _undo = [];
    private readonly Stack<IReadOnlyList<string>> _redo = [];

    internal ChooseLightsViewModel(IEnumerable<TileViewModel> tiles, IReadOnlyList<string> pinned)
    {
        Pinned = pinned;
        Choices = [.. tiles.Select(t => new LightChoice(t, this))];
    }

    public IReadOnlyList<LightChoice> Choices { get; }
    public IReadOnlyList<string> Pinned { get; private set; }
    public string Count => $"{Pinned.Count} of {TilesScreenViewModel.TilesPerScreen} pinned";
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    internal bool IsFull => Pinned.Count >= TilesScreenViewModel.TilesPerScreen;
    internal bool IsPinned(string id) => Pinned.Contains(id);

    internal void SetPinned(string id, bool pinned)
    {
        if (pinned == IsPinned(id) || (pinned && IsFull)) return;
        _undo.Push(Pinned);
        _redo.Clear();
        Set(pinned ? [.. Pinned, id] : [.. Pinned.Where(p => p != id)]);
    }

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    private void Step(Stack<IReadOnlyList<string>> from, Stack<IReadOnlyList<string>> to)
    {
        if (from.Count == 0) return;
        to.Push(Pinned);
        Set(from.Pop());
    }

    private void Set(IReadOnlyList<string> pinned)
    {
        Pinned = pinned;
        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        foreach (var choice in Choices) choice.Refresh();
    }
}
