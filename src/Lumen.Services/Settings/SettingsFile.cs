using System.Globalization;
using Lumen.Core;

namespace Lumen.Services.Storage;

/// <summary>
/// The shape of the file on disk. Plain setters are deliberate: generated JSON code ignores the
/// defaults of init-only properties, so a setting added in an update would load as false or null.
/// </summary>
internal sealed class SettingsFile
{
    private static readonly Settings Defaults = new();

    public List<LightFile>? Lights { get; set; }
    public List<string>? PinnedLightIds { get; set; }
    public List<string>? Colours { get; set; }
    public bool ShowGreeting { get; set; } = Defaults.ShowGreeting;
    public bool ShowWeather { get; set; } = Defaults.ShowWeather;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? PlaceName { get; set; }
    public string? SpeakerId { get; set; }
    public Dictionary<string, string>? BulbNames { get; set; }
    public bool DimScreen { get; set; } = Defaults.DimScreen;
    public List<string>? PageOrder { get; set; }
    public List<string>? Daylight { get; set; }
    public List<RoutineFile>? Routines { get; set; }
    public List<string>? StreamingServices { get; set; }
    public string? ThemeId { get; set; }

    public static SettingsFile From(Settings s) => new()
    {
        Lights = [.. (s.Lights ?? []).Select(l => new LightFile { Id = l.Id, Name = l.Name, BulbIds = [.. l.BulbIds] })],
        PinnedLightIds = [.. s.PinnedLightIds ?? []],
        Colours = [.. s.Colours ?? []],
        ShowGreeting = s.ShowGreeting,
        ShowWeather = s.ShowWeather,
        Latitude = s.Latitude,
        Longitude = s.Longitude,
        PlaceName = s.PlaceName,
        SpeakerId = s.SpeakerId,
        BulbNames = new(s.BulbNames ?? new Dictionary<string, string>()),
        DimScreen = s.DimScreen,
        PageOrder = [.. s.PageOrder ?? []],
        Daylight = [.. s.Daylight ?? []],
        Routines = [.. (s.Routines ?? []).Select(RoutineFile.From)],
        StreamingServices = [.. s.StreamingServices ?? []],
        ThemeId = s.ThemeId,
    };

    public Settings ToSettings() => new()
    {
        Lights = [.. (Lights ?? []).Where(l => l?.Id is not null).Select(l => new Light(l.Id!, l.Name ?? "", l.BulbIds ?? []))],
        PinnedLightIds = PinnedLightIds ?? [],
        Colours = Colours ?? [],
        ShowGreeting = ShowGreeting,
        ShowWeather = ShowWeather,
        Latitude = Latitude,
        Longitude = Longitude,
        PlaceName = PlaceName,
        SpeakerId = SpeakerId,
        BulbNames = BulbNames ?? [],
        DimScreen = DimScreen,
        PageOrder = PageOrder ?? [],
        Daylight = Daylight ?? [],
        Routines = [.. (Routines ?? []).Where(r => r?.Id is not null).Select(r => r.ToRoutine())],
        StreamingServices = StreamingServices ?? [],
        ThemeId = ThemeId,
    };
}

internal sealed class LightFile
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public List<string>? BulbIds { get; set; }
}

internal sealed class RoutineFile
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Icon { get; set; }
    public List<RoutineBulbFile>? Bulbs { get; set; }
    public ScheduleFile? Schedule { get; set; }

    public static RoutineFile From(Routine r) => new()
    {
        Id = r.Id,
        Name = r.Name,
        Icon = r.Icon,
        Bulbs = [.. r.Bulbs.Select(b => new RoutineBulbFile
        {
            BulbId = b.Key, IsOn = b.Value.IsOn, Brightness = b.Value.Brightness, IsWhite = b.Value.Mode == LightMode.White,
            R = b.Value.R, G = b.Value.G, B = b.Value.B, Warmth = b.Value.Warmth,
        })],
        Schedule = r.Schedule is null ? null : ScheduleFile.From(r.Schedule),
    };

    public Routine ToRoutine()
    {
        var bulbs = new Dictionary<string, LightState>(StringComparer.Ordinal);
        foreach (var b in (Bulbs ?? []).Where(b => b?.BulbId is not null))
        {
            bulbs[b.BulbId!] = new LightState(b.IsOn, b.Brightness, b.IsWhite ? LightMode.White : LightMode.Colour, b.R, b.G, b.B, b.Warmth);
        }
        return new Routine(Id!, Name ?? "", Icon ?? "", bulbs) { Schedule = Schedule?.ToSchedule() };
    }
}

/// <summary>Kept as text, so one damaged time cannot make the whole file unreadable.</summary>
internal sealed class ScheduleFile
{
    private const string TimeFormat = "HH:mm", LastFormat = "yyyy-MM-ddTHH:mm:ss";

    public string? Time { get; set; }
    public List<string>? Days { get; set; }
    public bool IsOn { get; set; }
    public string? Last { get; set; }

    public static ScheduleFile From(RoutineSchedule s) => new()
    {
        Time = s.Time.ToString(TimeFormat, CultureInfo.InvariantCulture),
        Days = [.. s.Days.Select(d => d.ToString())],
        IsOn = s.IsOn,
        Last = s.Last?.ToString(LastFormat, CultureInfo.InvariantCulture),
    };

    public RoutineSchedule? ToSchedule()
    {
        if (!TimeOnly.TryParseExact(Time, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return null;
        var names = Days ?? [];
        return new RoutineSchedule(time, [.. Enum.GetValues<DayOfWeek>().Where(d => names.Contains(d.ToString()))], IsOn)
        {
            Last = DateTime.TryParseExact(Last, LastFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var last) ? last : null,
        };
    }
}

internal sealed class RoutineBulbFile
{
    public string? BulbId { get; set; }
    public bool IsOn { get; set; }
    public int Brightness { get; set; }
    public bool IsWhite { get; set; }
    public byte R { get; set; }
    public byte G { get; set; }
    public byte B { get; set; }
    public int Warmth { get; set; }
}
