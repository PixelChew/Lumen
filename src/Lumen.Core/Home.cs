namespace Lumen.Core;

public enum Sky { Clear, PartlyCloudy, Cloudy, Fog, Rain, Storm, Snow }

public sealed record HourForecast(DateTimeOffset Time, double Temperature, Sky Sky, bool IsNight);
public sealed record DayForecast(DateOnly Date, double High, double Low, Sky Sky);

/// <summary>Temperatures are actual, in Celsius. Wind is in km/h.</summary>
public sealed record Weather(double Temperature, Sky Sky, bool IsNight, double High, double Low, int RainChance, double Wind,
    IReadOnlyList<HourForecast> Hours, IReadOnlyList<DayForecast> Days, DateTimeOffset Updated);

public interface IWeatherService
{
    Task<Weather> GetAsync(double latitude, double longitude, CancellationToken ct = default);
}

/// <summary>Everything Lumen remembers. Never holds a password or token.</summary>
public sealed record Settings
{
    public IReadOnlyList<Light> Lights { get; init; } = [];
    /// <summary>Up to six show on Home. The rest flow onto lights screens.</summary>
    public IReadOnlyList<string> PinnedLightIds { get; init; } = [];
    /// <summary>The five editable colours, as #RRGGBB.</summary>
    public IReadOnlyList<string> Colours { get; init; } = [];
    public bool ShowGreeting { get; init; } = true;
    public bool ShowWeather { get; init; } = true;
    public double? Latitude { get; init; }
    public double? Longitude { get; init; }
    /// <summary>The town the weather is for, as shown in settings.</summary>
    public string? PlaceName { get; init; }
    public string? SpeakerId { get; init; }
    /// <summary>What each bulb is called inside a group.</summary>
    public IReadOnlyDictionary<string, string> BulbNames { get; init; } = new Dictionary<string, string>();
    /// <summary>Panel mode: the screen goes dark when nobody has touched it for a while.</summary>
    public bool DimScreen { get; init; } = true;
    /// <summary>The pages in the order they are swiped through, by name. Empty means the usual order.</summary>
    public IReadOnlyList<string> PageOrder { get; init; } = [];
    /// <summary>The bulbs that follow Daylight.</summary>
    public IReadOnlyList<string> Daylight { get; init; } = [];
    /// <summary>In the order they show. There is no fixed limit.</summary>
    public IReadOnlyList<Routine> Routines { get; init; } = [];
    /// <summary>The streaming services the user subscribes to, used to filter Movies and TV.</summary>
    public IReadOnlyList<string> StreamingServices { get; init; } = [];
    /// <summary>The chosen theme id. Null or empty means the default look.</summary>
    public string? ThemeId { get; init; }
}

public sealed record Place(string Name, string Region, double Latitude, double Longitude)
{
    public override string ToString() => Region.Length == 0 ? Name : $"{Name}, {Region}";
}

public interface IPlaceService
{
    /// <summary>Towns that match what has been typed, best first.</summary>
    Task<IReadOnlyList<Place>> SearchAsync(string text, CancellationToken ct = default);
    /// <summary>Where this device is. Null when Windows does not allow it or does not know.</summary>
    Task<Place?> FindMeAsync(CancellationToken ct = default);
}

public interface ISettingsStore
{
    Task<Settings> LoadAsync(CancellationToken ct = default);
    Task SaveAsync(Settings settings, CancellationToken ct = default);
}
