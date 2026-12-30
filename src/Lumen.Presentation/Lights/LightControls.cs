using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;

namespace Lumen.Presentation.Lights;

public sealed partial class Swatch(string name, Rgb colour, int? warmth) : ObservableObject
{
    public string Name { get; } = name;
    public Rgb Colour { get; } = colour;
    public int? Warmth { get; } = warmth;
    /// <summary>The white that follows the time of day.</summary>
    public bool IsDaylight { get; init; }
    [ObservableProperty] public partial bool IsSelected { get; internal set; }
}

/// <summary>Power, brightness and colour for any set of bulbs. The room, a selection and a single light all use this.</summary>
public sealed partial class LightControls : ObservableObject
{
    private readonly ILightTarget _lights;
    private readonly Func<IReadOnlyList<string>> _all;
    private readonly Func<IReadOnlyList<string>> _toChange;
    private readonly bool _marksColour;
    private readonly string _key;
    private bool _modeChosen;
    private IReadOnlyList<Swatch> _colours = [];
    private readonly IReadOnlyList<Swatch> _whites;

    /// <param name="all">Every bulb these controls stand for.</param>
    /// <param name="toChange">The bulbs that brightness and colour go to.</param>
    /// <param name="marksColour">Whether the current colour gets a ring.</param>
    internal LightControls(string key, ILightTarget lights, Func<IReadOnlyList<string>> all,
        Func<IReadOnlyList<string>> toChange, bool marksColour, IReadOnlyList<Rgb> colours)
    {
        _key = key;
        _lights = lights;
        _all = all;
        _toChange = toChange;
        _marksColour = marksColour;
        _whites = [.. Palette.Whites.Select((c, i) => new Swatch($"White {i + 1}", c, Palette.WarmthOf(i))),
            .. lights.HasDaylight ? new[] { new Swatch("Daylight", Palette.White(50), null) { IsDaylight = true } } : []];
        Swatches = [];
        SetColours(colours);
    }

    public bool HasDaylight => _lights.HasDaylight;
    [ObservableProperty] public partial bool IsOn { get; private set; }
    [ObservableProperty] public partial string LevelText { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<Swatch> Swatches { get; private set; }

    /// <summary>The slider, 0 to 100. Moving it goes in steps of 10, and 0 is off.</summary>
    public double Level
    {
        get => _level;
        set
        {
            if (value == _level || double.IsNaN(value)) return;
            var step = (int)Math.Round(Math.Clamp(value, 0, 100) / 10, MidpointRounding.AwayFromZero) * 10;
            if (step == _level)
            {
                // Puts the thumb back on the step.
                OnPropertyChanged();
                return;
            }
            Send("level", step == 0 ? new LightChange { IsOn = false } : new LightChange { IsOn = true, Brightness = step });
        }
    }
    private double _level;

    /// <summary>0 shows the colours and 1 shows the whites.</summary>
    public int ModeIndex
    {
        get => _modeIndex;
        set
        {
            if (value is not (0 or 1)) return;
            _modeChosen = true;
            ShowMode(value);
        }
    }
    private int _modeIndex;

    public void TogglePower() => _lights.Change(_key + ":power", _all(), new LightChange { IsOn = !_lights.Look(_all()).IsOn });

    public void Pick(Swatch swatch)
    {
        if (swatch.IsDaylight) _lights.Follow(_key + ":colour", _all(), _toChange());
        else Send("colour", swatch.Warmth is { } warmth
            ? new LightChange { IsOn = true, Warmth = warmth }
            : new LightChange { IsOn = true, Colour = (swatch.Colour.R, swatch.Colour.G, swatch.Colour.B) });
    }

    internal void SetColours(IReadOnlyList<Rgb> colours)
    {
        _colours = [.. colours.Select((c, i) => new Swatch($"Colour {i + 1}", c, null))];
        Swatches = _modeIndex == 1 ? _whites : _colours;
    }

    /// <summary>The panel opens on the same swatches the room controls are showing.</summary>
    internal void OpenOn(int mode)
    {
        _modeChosen = true;
        ShowMode(mode);
    }

    internal void Refresh()
    {
        var look = _lights.Look(_all());
        IsOn = look.IsOn;
        LevelText = look.IsOn ? $"{look.Brightness}%" : "Off";
        SetProperty(ref _level, look.IsOn ? look.Brightness : 0, nameof(Level));
        // The room shows this one ring too, because Daylight goes on by itself afterwards.
        var follows = _lights.Follows(_all());
        if (HasDaylight) _whites[^1].IsSelected = follows;
        if (!_marksColour) return;
        if (!_modeChosen && look.IsKnown) ShowMode(look.Mode == LightMode.White ? 1 : 0);
        foreach (var swatch in _colours) swatch.IsSelected = look is { IsOn: true, Mode: LightMode.Colour } && look.Colour == swatch.Colour;
        foreach (var swatch in _whites.Where(s => !s.IsDaylight))
        {
            swatch.IsSelected = !follows && look is { IsOn: true, Mode: LightMode.White } && Math.Abs(look.Warmth - swatch.Warmth!.Value) <= 5;
        }
    }

    private void Send(string what, LightChange change) => _lights.Change($"{_key}:{what}", _toChange(), change);

    private void ShowMode(int index)
    {
        if (SetProperty(ref _modeIndex, index, nameof(ModeIndex))) Swatches = index == 1 ? _whites : _colours;
    }
}
