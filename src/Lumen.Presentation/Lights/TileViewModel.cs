using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;

namespace Lumen.Presentation.Lights;

/// <summary>Which of the approved tile layouts a tile uses.</summary>
public enum TileSize
{
    /// <summary>Home with the weather and a battery warning.</summary>
    HomeSmall,
    /// <summary>Home with the weather.</summary>
    Home,
    /// <summary>Home without the weather.</summary>
    HomeTall,
    /// <summary>A lights screen, three across.</summary>
    Grid,
    /// <summary>A lights screen of four, and the top row of five.</summary>
    Quad,
    /// <summary>A lights screen of one or two, with a brightness slider on the tile.</summary>
    Half,
    /// <summary>A lights screen of three tall tiles, each with a brightness slider.</summary>
    Tall,
}

/// <summary>What the press and hold panel is changing: the whole light, or one light in a group.</summary>
public sealed partial class LightPart : ObservableObject
{
    private readonly LightsController _lights;
    private readonly IReadOnlyList<string> _bulbs;

    internal LightPart(string name, LightsController lights, IReadOnlyList<string> bulbs, LightControls controls) =>
        (Name, _lights, _bulbs, Controls) = (name, lights, bulbs, controls);

    public string Name { get; }
    public LightControls Controls { get; }
    [ObservableProperty] public partial LightAppearance Icon { get; private set; } = LightAppearance.Off;

    internal void Refresh()
    {
        Icon = LightAppearance.From(_lights.Look(_bulbs));
        Controls.Refresh();
    }
}

/// <summary>One light on screen. A group behaves as one light.</summary>
public sealed partial class TileViewModel : ObservableObject
{
    public const string ProblemText = "Could not connect";

    private readonly LightsController _lights;

    internal TileViewModel(Light light, LightsController lights, IReadOnlyList<Rgb> colours, IReadOnlyDictionary<string, string>? names = null)
    {
        Light = light;
        _lights = lights;
        Controls = new LightControls("light:" + light.Id, lights, () => light.BulbIds, () => light.BulbIds, marksColour: true, colours);
        Part = new LightPart(light.BulbIds.Count > SmallGroup ? $"All ({light.BulbIds.Count})" : "All", lights, light.BulbIds, Controls);
        Parts = !light.IsGroup ? [Part] : [Part, .. light.BulbIds.Select((id, i) => new LightPart(
            names is not null && names.TryGetValue(id, out var name) && name.Length > 0 ? name : $"Light {i + 1}", lights, [id],
            new LightControls("bulb:" + id, lights, () => [id], () => [id], marksColour: true, colours)))];
        CountText = light.IsGroup ? $"{light.BulbIds.Count} lights" : "";
        Refresh();
    }

    private const int SmallGroup = 3;

    public Light Light { get; }
    public bool IsGroup => Light.IsGroup;
    /// <summary>Shown in the corner of a group.</summary>
    public string CountText { get; }
    /// <summary>The whole light first, then each light in the group.</summary>
    public IReadOnlyList<LightPart> Parts { get; }
    [ObservableProperty] public partial LightPart Part { get; set; }
    /// <summary>One for each light in the group, in its own colour.</summary>
    [ObservableProperty] public partial IReadOnlyList<LightAppearance> Discs { get; private set; } = [];
    public string Id => Light.Id;
    public string Name => Light.Name;
    public LightControls Controls { get; }

    [ObservableProperty] public partial bool IsOn { get; private set; }
    [ObservableProperty] public partial bool HasProblem { get; private set; }
    [ObservableProperty] public partial string Status { get; private set; } = "";
    [ObservableProperty] public partial LightAppearance Icon { get; private set; } = LightAppearance.Off;
    [ObservableProperty] public partial TileSize Size { get; internal set; }
    [ObservableProperty] public partial bool IsEditing { get; internal set; }
    /// <summary>Ticked in Select mode.</summary>
    [ObservableProperty] public partial bool IsSelected { get; set; }

    /// <summary>Another light is being held over this one, ready to be dropped.</summary>
    [ObservableProperty] public partial bool IsDropTarget { get; set; }

    public void Toggle(int? disc = null) =>
        (IsGroup && disc is { } i && i >= 0 && i + 1 < Parts.Count ? Parts[i + 1].Controls : Controls).TogglePower();

    internal void Refresh()
    {
        var look = _lights.Look(Light.BulbIds);
        HasProblem = !look.IsReachable;
        IsOn = look.IsOn;
        Icon = LightAppearance.From(look);
        Status = !look.IsReachable ? ProblemText : !look.IsKnown ? "" : look.IsOn ? $"{look.Brightness}%" : "Off";
        if (IsGroup)
        {
            var discs = Light.BulbIds.Select(id => LightAppearance.From(_lights.Look([id]))).ToList();
            if (!discs.SequenceEqual(Discs)) Discs = discs;
        }
        foreach (var part in Parts) part.Refresh();
    }

    /// <summary>The panel always opens on the whole light.</summary>
    internal void Open(int mode)
    {
        Part = Parts[0];
        foreach (var part in Parts) part.Controls.OpenOn(mode);
        Refresh();
    }

    internal void SetColours(IReadOnlyList<Rgb> colours)
    {
        foreach (var part in Parts) part.Controls.SetColours(colours);
        Refresh();
    }
}
