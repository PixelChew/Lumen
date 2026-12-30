using Lumen.Core;

namespace Lumen.Presentation.Sample;

/// <summary>Made up lights, weather and battery for checking screens. Nothing here reaches a real bulb, a speaker or the internet.</summary>
public static class SampleHome
{
    /// <summary>Fewer lights show the other layouts, and a low battery shows the warnings.</summary>
    /// <param name="music">playing or paused.</param>
    /// <param name="view">groups, setup or empty.</param>
    /// <param name="movies">off, to see Home without a TMDB key.</param>
    /// <param name="fail">Any of lights, weather and music, to see Lumen start without them.</param>
    /// <param name="theme">Built-in theme id, or path to a .lumenskin file or theme folder.</param>
    public static AppServices Create(int? lights = null, int? battery = null, string? music = null, string? view = null, Sky sky = Sky.Clear, int? hour = null, string? fail = null, int? update = null, string? movies = null, string? theme = null)
    {
        var shown = view switch
        {
            "groups" => Groups,
            "setup" => New,
            "empty" => [],
            _ => [.. Lights.Take(lights ?? Lights.Count)],
        };
        bool Fails(string what) => fail?.Contains(what, StringComparison.OrdinalIgnoreCase) == true;
        var isNew = view is "setup" or "empty";
        var themeId = string.IsNullOrWhiteSpace(theme) ? null : theme.Trim();
        var bulbs = new SampleBulbs(shown, isSignedIn: !isNew, isOffline: Fails("lights"));
        var time = new SampleTime(hour ?? 21);
        var settings = isNew ? new Settings { ThemeId = themeId } : new Settings
        {
            Lights = [.. shown.Select(l => l.Light)],
            PinnedLightIds = [.. shown.Take(6).Select(l => l.Light.Id)],
            Latitude = 0,
            Longitude = 0,
            PlaceName = "Newcastle",
            SpeakerId = music is null && !Fails("music") ? null : "sample-soundbar",
            Routines = SampleRoutines(shown),
            ThemeId = themeId,
        };
        var themes = new SampleThemes(themeId);
        return new AppServices(bulbs, bulbs, new SampleWeather(time, sky, Fails("weather")), new SampleSettings(settings), new SampleDevice(battery ?? 86), time, static () => { },
            new SamplePlaces(), new SampleSystem(), () => new SampleMusic(music, time, Fails("music")), new SampleCovers(), new SampleUpdates(update),
            // Writes and reads only the file picked.
            Backup: new Lumen.Services.Storage.BackupService(time, themes),
            Picks: new SamplePicks(movies != "off"), Themes: themes, TapoSetup: new SampleTapoSetup(),
            LanSetups: [new SampleLanSetup("surplife", "Surplife"), new SampleLanSetup("yeelight", "Yeelight")]);
    }

    // Sample mode previews all provider rows without network access or stored credentials.
    private sealed class SampleTapoSetup : ILocalBulbSetup
    {
        public int LightCount => 0;
        public bool UsesCloud => false;
        public Task<string?> ConfigureAsync(string username, string password, TapoConnectionMode mode = TapoConnectionMode.Local, CancellationToken ct = default) => Task.FromResult<string?>("Sample mode cannot connect to real lights.");
        public void Forget() { }
    }

    private sealed class SampleLanSetup(string id, string name) : ILanBulbSetup
    {
        public string Id => id;
        public string Name => name;
        public string Instructions => "Sample mode does not connect to real lights.";
        public int LightCount => 0;
        public Task<string?> ConfigureAsync(CancellationToken ct = default) => Task.FromResult<string?>("Sample mode cannot connect to real lights.");
        public void Forget() { }
    }

    private static IReadOnlyList<Routine> SampleRoutines(IReadOnlyList<(Light Light, LightState State, bool IsReachable)> shown)
    {
        Routine Make(string name, params (int Light, bool IsOn, int Brightness, int Rgb)[] looks) => new("sample-" + name, name, name,
            looks.Where(l => l.Light < shown.Count).SelectMany(l => shown[l.Light].Light.BulbIds.Select(id => (id, l))).ToDictionary(
                x => x.id,
                x => new LightState(x.l.IsOn, x.l.Brightness, LightMode.Colour, (byte)(x.l.Rgb >> 16), (byte)(x.l.Rgb >> 8), (byte)x.l.Rgb, 50),
                StringComparer.Ordinal));

        return
        [
            Make("Movie", (0, false, 50, 0), (1, true, 20, 0xFF8A2A), (3, true, 30, 0x2B55FF), (4, true, 30, 0x2B55FF)),
            Make("Reading", (2, true, 100, 0xFFD6AE), (0, true, 40, 0xFFD6AE)) with
            {
                Schedule = new RoutineSchedule(new TimeOnly(7, 0),
                    [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday], IsOn: true),
            },
            Make("Night", (0, false, 50, 0), (1, false, 50, 0), (2, false, 50, 0), (3, false, 50, 0), (4, false, 50, 0), (5, true, 10, 0xFF4438)),
        ];
    }

    private static readonly LightState Off = new(false, 65, LightMode.Colour, 0xFF, 0x8A, 0x2A, 50);

    /// <summary>The group tiles.</summary>
    private static IReadOnlyList<(Light Light, LightState State, bool IsReachable)> Groups { get; } =
    [
        Lamp("Ceiling 1", 65, 0xFF8A2A, bulbs: 3),
        Lamp("Ceiling 2", 65, 0xFF8A2A, bulbs: 3),
        Lamp("Shelf lamp", 100, 0xFFD6AE),
        Lamp("Wall lights", 65, 0xFF8A2A, bulbs: 10),
    ];

    private static IReadOnlyList<(Light Light, LightState State, bool IsReachable)> New { get; } =
        [.. new[] { "Ceiling 1", "Ceiling 2", "Ceiling 3", "Floor lamp", "Reading lamp", "TV left", "TV right", "Desk lamp" }.Select(n => Lamp(n, 80, 0xFFA757))];

    /// <summary>Lights inside the sample groups that differ from the rest.</summary>
    internal static LightState StateOf(string bulbId, LightState usual)
    {
        int? rgb = bulbId switch
        {
            "sample-ceiling-1-2" or "sample-wall-lights-4" or "sample-wall-lights-5" => 0x12C9A8,
            "sample-wall-lights-6" or "sample-wall-lights-7" => 0x2B55FF,
            "sample-wall-lights-8" => 0x3CCB5A,
            "sample-wall-lights-9" => 0xFF4438,
            _ => null,
        };
        if (bulbId is "sample-ceiling-1-3" or "sample-wall-lights-10") return Off;
        return rgb is { } c ? usual with { R = (byte)(c >> 16), G = (byte)(c >> 8), B = (byte)c } : usual;
    }

    internal static IReadOnlyList<(Light Light, LightState State, bool IsReachable)> Lights { get; } =
    [
        Lamp("Ceiling", 80, 0xFFA757),
        Lamp("Floor lamp", 65, 0xFF8A2A),
        Lamp("Reading lamp", 100, 0xFFD6AE),
        Lamp("TV left", 40, 0x2B55FF),
        Lamp("TV right", 50, 0x2B55FF, isReachable: false),
        Lamp("Desk lamp", 50, 0xFF8A2A, isOn: false),
        Lamp("Kitchen pendant", 85, 0xFFB347),
        Lamp("Bookshelf strip", 70, 0xFF6B5B, bulbs: 3),
        Lamp("Dining overhead", 100, 0xFFE0B5),
        Lamp("Plant uplight", 55, 0x12C9A8),
        Lamp("Hallway sconce", 50, 0xFF8A2A, isOn: false),
        Lamp("Balcony lantern", 50, 0xFF8A2A, isReachable: false),
    ];

    private static (Light, LightState, bool) Lamp(string name, int brightness, int rgb, bool isOn = true, bool isReachable = true, int bulbs = 1)
    {
        var id = "sample-" + name.ToLowerInvariant().Replace(' ', '-');
        return (new Light(id, name, [.. Enumerable.Range(1, bulbs).Select(i => $"{id}-{i}")]),
            new LightState(isOn, brightness, LightMode.Colour, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 50), isReachable);
    }
}

/// <summary>Starts at 9:12 pm on Monday 28 December and runs from there.</summary>
internal sealed class SampleTime(int hour) : TimeProvider
{
    private readonly DateTimeOffset Start = new(2026, 12, 28, hour, 12, 0, TimeSpan.FromHours(11));
    private readonly long _started = System.GetTimestamp();

    public override TimeZoneInfo LocalTimeZone { get; } =
        TimeZoneInfo.CreateCustomTimeZone("Sample", TimeSpan.FromHours(11), "Sample", "Sample");

    public override DateTimeOffset GetUtcNow() => (Start + System.GetElapsedTime(_started)).ToUniversalTime();
}

internal sealed class SampleBulbs : IBulbService, IBulbAccount
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(150);
    private readonly Lock _gate = new();
    private readonly Dictionary<string, BulbStatus> _bulbs = [];
    private readonly List<Bulb> _list = [];
    private readonly bool _isOffline;

    public SampleBulbs(IReadOnlyList<(Light Light, LightState State, bool IsReachable)> lights, bool isSignedIn, bool isOffline)
    {
        _isOffline = isOffline;
        IsSignedIn = isSignedIn;
        foreach (var (light, state, isReachable) in lights)
        {
            foreach (var id in light.BulbIds)
            {
                _list.Add(new Bulb(id, light.Name, "sample", "1.0"));
                _bulbs[id] = new BulbStatus(id, isReachable, isReachable ? SampleHome.StateOf(id, state) : null);
            }
        }
    }

    public ConnectionStatus Status => IsSignedIn ? ConnectionStatus.Connected : ConnectionStatus.SignedOut;
    public event EventHandler<ConnectionStatus>? StatusChanged;
    public event EventHandler<BulbStatus>? BulbChanged;

    public bool IsSignedIn { get; private set; }
    public string? Email => IsSignedIn ? "name@example.com" : null;

    /// <summary>Anything works, and nothing typed leaves this method.</summary>
    public Task<SignInResult> SignInAsync(string email, string password, string? code = null, CancellationToken ct = default)
    {
        SetSignedIn(true);
        return Task.FromResult(SignInResult.Success);
    }

    public Task<bool> RestoreAsync(CancellationToken ct = default) => Task.FromResult(IsSignedIn);

    public Task SignOutAsync(CancellationToken ct = default)
    {
        SetSignedIn(false);
        return Task.CompletedTask;
    }

    private void SetSignedIn(bool isSignedIn)
    {
        IsSignedIn = isSignedIn;
        StatusChanged?.Invoke(this, Status);
    }

    public Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default) =>
        _isOffline ? Task.FromException<IReadOnlyList<Bulb>>(new IOException("Sample")) : Task.FromResult<IReadOnlyList<Bulb>>(_list);

    public Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult(_bulbs[bulbId]);
    }

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default)
    {
        await Task.Delay(Delay, ct).ConfigureAwait(false);
        var results = new List<BulbResult>();
        foreach (var id in bulbIds)
        {
            BulbStatus status;
            lock (_gate)
            {
                status = _bulbs[id];
                if (status.State is { } state) _bulbs[id] = status = status with { State = Lumen.Presentation.Lights.LightChanges.Apply(state, change) };
            }
            if (status.IsReachable) BulbChanged?.Invoke(this, status);
            results.Add(new BulbResult(id, status.IsReachable));
        }
        return results;
    }

    public Task IdentifyAsync(string bulbId, CancellationToken ct = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class SampleWeather(TimeProvider time, Sky sky, bool isOffline) : IWeatherService
{
    public Task<Weather> GetAsync(double latitude, double longitude, CancellationToken ct = default)
    {
        if (isOffline) return Task.FromException<Weather>(new IOException("Sample"));
        var now = time.GetLocalNow();
        var hour = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Offset);
        double[] temperatures = [20, 19, 19, 18, 18, 17, 17];
        static bool IsNight(DateTimeOffset at) => at.Hour is < 6 or >= 20;
        (double High, double Low, Sky Sky)[] days = [(28, 16, Sky.Clear), (25, 15, Sky.PartlyCloudy), (21, 14, Sky.Rain), (24, 15, Sky.PartlyCloudy), (27, 16, Sky.Clear)];
        return Task.FromResult(new Weather(21, sky, IsNight(now), 29, 17, 0, 8,
            [.. temperatures.Select((t, i) => new HourForecast(hour.AddHours(i + 1), t, sky, IsNight(hour.AddHours(i + 1))))],
            [.. days.Select((d, i) => new DayForecast(DateOnly.FromDateTime(now.DateTime).AddDays(i + 1), d.High, d.Low, d.Sky))], now));
    }
}

internal sealed class SampleSettings(Settings settings) : ISettingsStore
{
    private Settings _settings = settings;

    public Task<Settings> LoadAsync(CancellationToken ct = default) => Task.FromResult(_settings);

    public Task SaveAsync(Settings settings, CancellationToken ct = default)
    {
        _settings = settings;
        return Task.CompletedTask;
    }
}

internal sealed class SampleDevice(int battery) : IDeviceStatus
{
    public DeviceStatus Read() => new(WifiLevel.Strong, battery, false, "Home Wi-Fi");
    public event EventHandler? Changed { add { } remove { } }
}
