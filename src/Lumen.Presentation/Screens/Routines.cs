using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

/// <summary>A picture to tell routines apart, from the Windows icon font. The name is what is saved.</summary>
public sealed class RoutineIcon(string name, string glyph)
{
    public string Name { get; } = name;
    public string Glyph { get; } = glyph;
    public override string ToString() => Name;

    public static IReadOnlyList<RoutineIcon> All { get; } =
    [
        new("Movie", "\uE8B2"),
        new("Reading", "\uE736"),
        new("Night", "\uE708"),
        new("Bright", "\uE706"),
        new("Music", "\uE8D6"),
        new("Games", "\uE7FC"),
        new("Coffee", "\uEC32"),
        new("Star", "\uE734"),
    ];

    public static RoutineIcon Named(string name) => All.FirstOrDefault(i => i.Name == name) ?? All[^1];
}

/// <summary>One button on the Routines page. The last one makes a new routine.</summary>
public sealed partial class RoutineViewModel : ObservableObject
{
    private const string NewText = "New routine";

    private RoutineViewModel(Routine? routine) => Routine = routine;

    internal static RoutineViewModel New() => new(null) { Name = NewText, Glyph = "\uE710" };
    internal static RoutineViewModel For(Routine routine) => new(routine) { Name = routine.Name };

    public Routine? Routine { get; private set; }
    public bool IsNew => Routine is null;

    [ObservableProperty] public partial string Name { get; private set; } = "";
    [ObservableProperty] public partial string Glyph { get; private set; } = "";
    /// <summary>One for each light, showing what the routine does to it.</summary>
    [ObservableProperty] public partial IReadOnlyList<LightAppearance> Discs { get; private set; } = [];
    [ObservableProperty] public partial string Status { get; private set; } = "";
    /// <summary>When it runs by itself, or empty.</summary>
    [ObservableProperty] public partial string Schedule { get; private set; } = "";
    [ObservableProperty] public partial bool HasProblem { get; private set; }

    internal void Show(Routine? routine, IReadOnlyList<TileViewModel> tiles, LightsController lights)
    {
        Routine = routine;
        if (routine is null)
        {
            HasProblem = lights.IsDisabled;
            return;
        }
        Name = routine.Name;
        Glyph = RoutineIcon.Named(routine.Icon).Glyph;
        Schedule = routine.Schedule is { IsOn: true } schedule ? Schedules.Text(schedule.Time, schedule.Days) : "";
        var discs = new List<LightAppearance>();
        var canReach = false;
        foreach (var tile in tiles)
        {
            var saved = tile.Light.BulbIds.Where(routine.Bulbs.ContainsKey).ToList();
            if (saved.Count == 0) continue;
            var looks = saved.Select(id => routine.Bulbs[id]).ToList();
            var main = looks.FirstOrDefault(l => l.IsOn) ?? looks[0];
            discs.Add(LightAppearance.From(isReachable: true, main.IsOn, main.Brightness, Palette.Of(main)));
            canReach |= lights.Look(saved).IsReachable;
        }
        if (!discs.SequenceEqual(Discs)) Discs = discs;
        HasProblem = discs.Count > 0 && !canReach;
        Status = HasProblem ? TileViewModel.ProblemText
            : discs.Count == 0 ? "No lights" : discs.Count == 1 ? "1 light" : $"{discs.Count} lights";
    }
}

/// <summary>The page of routines, after Home and any lights pages.</summary>
public sealed partial class RoutinesViewModel : ScreenViewModel
{
    private readonly RoutineViewModel _new = RoutineViewModel.New();

    public RoutinesViewModel() : base("Routines") => Items.Add(_new);

    public ObservableCollection<RoutineViewModel> Items { get; } = [];
    /// <summary>Says how to make the first one.</summary>
    [ObservableProperty] public partial bool IsEmpty { get; private set; } = true;

    /// <summary>Changes the list in place, so buttons that stay do not blink.</summary>
    internal void Show(IReadOnlyList<Routine> routines, IReadOnlyList<TileViewModel> tiles, LightsController lights)
    {
        for (var i = 0; i < routines.Count; i++)
        {
            var at = i;
            while (at < Items.Count && Items[at].Routine?.Id != routines[i].Id) at++;
            if (at == Items.Count) Items.Insert(i, RoutineViewModel.For(routines[i]));
            else if (at != i) Items.Move(at, i);
            Items[i].Show(routines[i], tiles, lights);
        }
        while (Items.Count > routines.Count + 1) Items.RemoveAt(routines.Count);
        _new.Show(null, tiles, lights);
        IsEmpty = routines.Count == 0;
    }
}

/// <summary>One light in the routine editor, showing how the routine would set it. Changing it never touches the real light.</summary>
public sealed partial class RoutineLightChoice : ObservableObject, ILightTarget
{
    private readonly IReadOnlyDictionary<string, LightState> _now;
    private readonly Dictionary<string, LightState> _looks;
    private readonly Action _changed;

    internal RoutineLightChoice(string name, IReadOnlyDictionary<string, LightState> now,
        IReadOnlyDictionary<string, LightState> saved, bool isIncluded, Action changed, IReadOnlyList<Rgb> colours)
    {
        (Name, _now, _changed) = (name, now, changed);
        // A light new to the routine starts with how it looks now.
        _looks = new Dictionary<string, LightState>(saved.Count > 0 ? saved : now, StringComparer.Ordinal);
        _isIncluded = isIncluded;
        Controls = new LightControls("routine", this, () => [.. _looks.Keys], () => [.. _looks.Keys], marksColour: true, colours);
        Refresh();
    }

    public string Name { get; }
    /// <summary>What saving would keep for this light's bulbs.</summary>
    internal IReadOnlyDictionary<string, LightState> Looks => _looks;
    /// <summary>The same controls a real light has.</summary>
    public LightControls Controls { get; }

    public bool IsIncluded
    {
        get => _isIncluded;
        set
        {
            if (SetProperty(ref _isIncluded, value)) _changed.Invoke();
        }
    }
    private bool _isIncluded;

    /// <summary>False for a light that cannot be reached and is not already in the routine.</summary>
    public bool CanChange => _looks.Count > 0;
    [ObservableProperty] public partial bool IsOn { get; private set; }
    [ObservableProperty] public partial Rgb Colour { get; private set; }
    [ObservableProperty] public partial string Text { get; private set; } = "";

    /// <summary>Takes how the light looks now. A bulb that cannot be reached keeps what it had.</summary>
    internal void UseNow()
    {
        foreach (var (id, state) in _now) _looks[id] = state;
        Refresh();
    }

    private void Refresh()
    {
        var look = LightsController.LookOf(true, _looks.Values);
        IsOn = look.IsOn;
        Colour = look.Colour;
        Text = !look.IsKnown ? TileViewModel.ProblemText : look.IsOn ? $"{LightChanges.Step(look.Brightness)}%" : "Off";
        Controls.Refresh();
    }

    LightLook ILightTarget.Look(IReadOnlyList<string> bulbIds)
    {
        var look = LightsController.LookOf(true, _looks.Values);
        // Shown as it will be sent, in steps of 10.
        return look with { Brightness = LightChanges.Step(look.Brightness) };
    }

    void ILightTarget.Change(string key, IReadOnlyList<string> bulbIds, LightChange change)
    {
        foreach (var id in bulbIds)
        {
            var look = LightChanges.Apply(_looks[id], change);
            // A light saved as off may have no colour. Turned on, it gets a white, because black is no light at all.
            if (look is { IsOn: true, Mode: LightMode.Colour, R: 0, G: 0, B: 0 }) look = look with { Mode = LightMode.White, Warmth = 50 };
            _looks[id] = look;
        }
        // Changing a light puts it in the routine.
        if (CanChange) IsIncluded = true;
        Refresh();
    }

    // A routine keeps a fixed white, so Daylight is not offered.
    bool ILightTarget.HasDaylight => false;
    bool ILightTarget.Follows(IReadOnlyList<string> bulbIds) => false;
    void ILightTarget.Follow(string key, IReadOnlyList<string> all, IReadOnlyList<string> now) { }
}

/// <summary>Makes a routine or changes one. A new one starts with how the lights looked when it was opened.</summary>
public sealed partial class RoutineEditorViewModel : ObservableObject
{
    public const int LongestName = 24;

    private readonly string _id;

    internal RoutineEditorViewModel(Routine? routine, IReadOnlyList<TileViewModel> tiles, LightsController lights, IReadOnlyList<Rgb> colours)
    {
        IsNew = routine is null;
        _id = routine?.Id ?? Guid.NewGuid().ToString("N");
        Name = routine?.Name ?? "";
        Icon = RoutineIcon.Named(routine?.Icon ?? RoutineIcon.All[0].Name);
        Lights = [.. tiles.Select(tile =>
        {
            var now = new Dictionary<string, LightState>(StringComparer.Ordinal);
            var saved = new Dictionary<string, LightState>(StringComparer.Ordinal);
            foreach (var id in tile.Light.BulbIds)
            {
                if (lights.StateOf(id) is { } state) now[id] = state;
                if (routine is not null && routine.Bulbs.TryGetValue(id, out var kept)) saved[id] = kept;
            }
            return new RoutineLightChoice(tile.Name, now, saved, IsNew ? now.Count > 0 : saved.Count > 0, Check, colours);
        })];
        _hadSchedule = routine?.Schedule is not null;
        var schedule = routine?.Schedule ?? new RoutineSchedule(new TimeOnly(7, 0), Schedules.Week, IsOn: false);
        (_time, _isScheduled) = (schedule.Time, schedule.IsOn);
        _days = [.. schedule.Days];
        Check();
    }

    public bool IsNew { get; }
    public string Heading => IsNew ? "New routine" : "Edit routine";
    public IReadOnlyList<RoutineIcon> Icons => RoutineIcon.All;
    public IReadOnlyList<RoutineLightChoice> Lights { get; }

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value ?? "")) Check();
        }
    }
    private string _name = "";

    public RoutineIcon Icon { get; set; }

    /// <summary>Sets every light in the editor to how it looks now.</summary>
    public void UseNow()
    {
        foreach (var light in Lights) light.UseNow();
    }

    // ---- Schedule ----

    private readonly bool _hadSchedule;
    private readonly HashSet<DayOfWeek> _days;

    /// <summary>The days in the order they are offered.</summary>
    public static IReadOnlyList<DayOfWeek> Week => Schedules.Week;
    public static string ShortName(DayOfWeek day) => Schedules.ShortName(day);

    public bool IsScheduled
    {
        get => _isScheduled;
        set
        {
            if (SetProperty(ref _isScheduled, value)) Check();
        }
    }
    private bool _isScheduled;

    public TimeOnly Time
    {
        get => _time;
        set
        {
            if (SetProperty(ref _time, value)) Check();
        }
    }
    private TimeOnly _time;

    public bool RunsOn(DayOfWeek day) => _days.Contains(day);

    public void SetDay(DayOfWeek day, bool runs)
    {
        if (runs ? _days.Add(day) : _days.Remove(day)) Check();
    }

    /// <summary>The schedule in words, or what is missing.</summary>
    [ObservableProperty] public partial string ScheduleText { get; private set; } = "";

    [ObservableProperty] public partial bool CanSave { get; private set; }

    private void Check()
    {
        // The name is set before the rest is ready.
        if (Lights is null || _days is null) return;
        CanSave = Name.Trim().Length > 0 && Lights.Any(l => l.IsIncluded && l.CanChange) && (!IsScheduled || _days.Count > 0);
        ScheduleText = _days.Count == 0 ? "Choose a day" : Schedules.Text(Time, _days);
    }

    internal Routine Build()
    {
        var bulbs = new Dictionary<string, LightState>(StringComparer.Ordinal);
        foreach (var light in Lights.Where(l => l.IsIncluded))
        {
            foreach (var (id, state) in light.Looks) bulbs[id] = state;
        }
        var name = Name.Trim();
        return new Routine(_id, name.Length > LongestName ? name[..LongestName] : name, Icon.Name, bulbs)
        {
            Schedule = IsScheduled || _hadSchedule ? new RoutineSchedule(Time, [.. Week.Where(_days.Contains)], IsScheduled) : null,
        };
    }
}
