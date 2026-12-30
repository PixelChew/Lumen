using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

/// <summary>The Edit colours panel. A change shows on the swatches at once and has its own undo.</summary>
public sealed partial class EditColoursViewModel : ObservableObject
{
    private static readonly TimeSpan OneSlide = TimeSpan.FromMilliseconds(700);

    private readonly Action<IReadOnlyList<Rgb>> _use;
    private readonly TimeProvider _time;
    private readonly Stack<IReadOnlyList<Rgb>> _undo = [];
    private readonly Stack<IReadOnlyList<Rgb>> _redo = [];
    private long _lastMix;
    private int _mixing = -1;

    internal EditColoursViewModel(IReadOnlyList<Rgb> colours, TimeProvider time, Action<IReadOnlyList<Rgb>> use) =>
        (Colours, _time, _use) = (colours, time, use);

    /// <summary>The colours to drag or tap.</summary>
    public static IReadOnlyList<Rgb> More { get; } =
    [
        new(0xFF, 0xE0, 0xB5), new(0xFF, 0xC1, 0x47), new(0xFF, 0x6B, 0x5B), new(0xFF, 0x3D, 0x8F), new(0xC4, 0x66, 0xFF), new(0x8A, 0x6B, 0xFF),
        new(0x60, 0xCD, 0xFF), new(0x12, 0xC9, 0xA8), new(0x5C, 0xE0, 0x7A), new(0xB8, 0xE8, 0x4A), new(0xFF, 0xFF, 0xFF), new(0xCF, 0xE4, 0xFF),
    ];

    [ObservableProperty] public partial IReadOnlyList<Rgb> Colours { get; private set; }
    [ObservableProperty] public partial int Selected { get; private set; }
    [ObservableProperty] public partial bool CanUndo { get; private set; }
    [ObservableProperty] public partial bool CanRedo { get; private set; }

    public Rgb Current => Colours[Selected];

    public void Select(int index)
    {
        if (index < 0 || index >= Colours.Count) return;
        _mixing = -1;
        Selected = index;
    }

    /// <summary>A preset was dropped on a swatch.</summary>
    public void Replace(int index, Rgb colour)
    {
        if (index < 0 || index >= Colours.Count) return;
        Select(index);
        Change(colour, joins: false);
    }

    /// <summary>A preset was tapped.</summary>
    public void Pick(Rgb colour) => Change(colour, joins: false);

    /// <summary>The colour wheel moved. One slide is one undo.</summary>
    public void Mix(Rgb colour) => Change(colour, joins: true);

    public void Undo() => Step(_undo, _redo);
    public void Redo() => Step(_redo, _undo);

    private void Change(Rgb colour, bool joins)
    {
        if (colour == Current) return;
        var isSameSlide = joins && _mixing == Selected && _time.GetElapsedTime(_lastMix) < OneSlide;
        if (!isSameSlide) _undo.Push(Colours);
        _redo.Clear();
        _mixing = joins ? Selected : -1;
        _lastMix = _time.GetTimestamp();
        Use([.. Colours.Select((c, i) => i == Selected ? colour : c)]);
    }

    private void Step(Stack<IReadOnlyList<Rgb>> from, Stack<IReadOnlyList<Rgb>> to)
    {
        if (from.Count == 0) return;
        _mixing = -1;
        to.Push(Colours);
        Use(from.Pop());
    }

    private void Use(IReadOnlyList<Rgb> colours)
    {
        Colours = colours;
        (CanUndo, CanRedo) = (_undo.Count > 0, _redo.Count > 0);
        _use(colours);
    }
}