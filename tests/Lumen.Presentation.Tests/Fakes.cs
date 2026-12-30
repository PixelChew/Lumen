using System.Collections.Concurrent;
using System.Diagnostics;
using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

/// <summary>Stands in for the screen's thread. Work only runs when the test asks for it.</summary>
internal sealed class FakeUi : IUiThread
{
    private readonly ConcurrentQueue<Action> _work = new();
    public void Post(Action action) => _work.Enqueue(action);
    public void Run() { while (_work.TryDequeue(out var action)) action(); }

    public async Task UntilAsync(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            Run();
            if (done()) return;
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), "Waited too long.");
            await Task.Delay(2);
        }
    }
}

internal sealed class FakeTime : TimeProvider
{
    public DateTimeOffset Now = new(2026, 12, 28, 21, 12, 30, TimeSpan.Zero);
    public TimeZoneInfo Zone = TimeZoneInfo.Utc;
    public override TimeZoneInfo LocalTimeZone => Zone;
    public override DateTimeOffset GetUtcNow() => Now;
    public override long GetTimestamp() => Now.Ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
}

internal sealed class FakeBulbs : IBulbService, IBulbAccount
{
    public readonly ConcurrentDictionary<string, BulbStatus> Bulbs = new();
    public readonly ConcurrentQueue<(string Id, LightChange Change)> Sent = new();
    /// <summary>When set, every send waits for this before it does anything.</summary>
    public TaskCompletionSource? Hold;
    /// <summary>What the bulb really does with a change, when that differs from what was asked.</summary>
    public Func<LightState, LightState>? Twist;
    public bool Refuse;
    public bool Offline;
    public bool SignedIn = true;

    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Connected;
    public event EventHandler<ConnectionStatus>? StatusChanged;
    public event EventHandler<BulbStatus>? BulbChanged;

    public void Add(string id, bool isOn = true, int brightness = 50, Rgb? colour = null, bool isReachable = true)
    {
        var c = colour ?? new Rgb(255, 0, 0);
        Bulbs[id] = new BulbStatus(id, isReachable, isReachable ? new LightState(isOn, brightness, LightMode.Colour, c.R, c.G, c.B, 0) : null);
    }

    public void Report(BulbStatus status) { Bulbs[status.BulbId] = status; BulbChanged?.Invoke(this, status); }
    public void Connection(ConnectionStatus status) { Status = status; StatusChanged?.Invoke(this, status); }

    public Task<IReadOnlyList<Bulb>> GetBulbsAsync(CancellationToken ct = default) =>
        Offline ? Task.FromException<IReadOnlyList<Bulb>>(new HttpRequestException()) : Task.FromResult<IReadOnlyList<Bulb>>([.. Bulbs.Keys.Order(StringComparer.Ordinal).Select(id => new Bulb(id, "Bulb " + id, "test", "1"))]);
    public Task<BulbStatus> GetStatusAsync(string bulbId, CancellationToken ct = default) => Task.FromResult(Bulbs[bulbId]);

    public async Task<IReadOnlyList<BulbResult>> ApplyAsync(IReadOnlyList<string> bulbIds, LightChange change, CancellationToken ct = default)
    {
        foreach (var id in bulbIds) Sent.Enqueue((id, change));
        if (Hold is { } hold) await hold.Task.WaitAsync(ct);
        var results = new List<BulbResult>();
        foreach (var id in bulbIds)
        {
            var bulb = Bulbs[id];
            var works = bulb.IsReachable && !Refuse;
            if (works)
            {
                var state = LightChangesFor(bulb.State!, change);
                Report(bulb with { State = Twist is null ? state : Twist(state) });
            }
            results.Add(new BulbResult(id, works));
        }
        return results;
    }

    private static LightState LightChangesFor(LightState s, LightChange c)
    {
        s = s with { IsOn = c.IsOn ?? s.IsOn, Brightness = c.Brightness ?? s.Brightness };
        if (c.Colour is { } x) s = s with { Mode = LightMode.Colour, R = x.R, G = x.G, B = x.B };
        if (c.Warmth is { } w) s = s with { Mode = LightMode.White, Warmth = w };
        return s;
    }

    public Task IdentifyAsync(string bulbId, CancellationToken ct = default) => Task.CompletedTask;
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public bool IsSignedIn => SignedIn;
    public string? Email => SignedIn ? "name@example.com" : null;
    public SignInResult Answer = SignInResult.Success;
    public readonly List<(string Email, string? Code)> SignIns = [];
    public Task<SignInResult> SignInAsync(string email, string password, string? code = null, CancellationToken ct = default)
    {
        SignIns.Add((email, code));
        if (Answer == SignInResult.Success) SignedIn = true;
        return Task.FromResult(Answer);
    }
    public Task<bool> RestoreAsync(CancellationToken ct = default) => Task.FromResult(SignedIn);
    public Task SignOutAsync(CancellationToken ct = default) { SignedIn = false; return Task.CompletedTask; }
}

internal sealed class FakeSettings(Settings settings) : ISettingsStore
{
    public Settings Saved = settings;
    public int Saves;
    public Task<Settings> LoadAsync(CancellationToken ct = default) => Task.FromResult(Saved);
    public Task SaveAsync(Settings settings, CancellationToken ct = default) { Saved = settings; Saves++; return Task.CompletedTask; }
}

internal sealed class FakeWeather : IWeatherService
{
    public Weather? Next;
    public int Calls;
    public Task<Weather> GetAsync(double latitude, double longitude, CancellationToken ct = default)
    {
        Calls++;
        return Next is null ? Task.FromException<Weather>(new HttpRequestException()) : Task.FromResult(Next);
    }
}

internal sealed class FakeDevice : IDeviceStatus
{
    public DeviceStatus Now = new(WifiLevel.Strong, 86, false);
    public DeviceStatus Read() => Now;
    public event EventHandler? Changed;
    public void Set(DeviceStatus status) { Now = status; Changed?.Invoke(this, EventArgs.Empty); }
}

internal sealed class FakePlaces : IPlaceService
{
    public Place? Here;
    public Task<IReadOnlyList<Place>> SearchAsync(string text, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Place>>([new Place("Newcastle", "Australia", -32.9, 151.8)]);
    public Task<Place?> FindMeAsync(CancellationToken ct = default) => Task.FromResult(Here);
}

internal sealed class FakeSystem : ISystemControls
{
    public readonly List<string> Asked = [];
    public void ChangeNetwork() => Asked.Add("network");
    public void RestartLumen() => Asked.Add("restart Lumen");
    public void Restart() => Asked.Add("restart");
    public void ShutDown() => Asked.Add("shut down");
    public void Exit() => Asked.Add("exit");
    public bool StartsWithWindows { get; set; }
}

internal sealed class FakeMusic : IMusicService
{
    public readonly ConcurrentQueue<string> Asked = new();
    public IReadOnlyList<Speaker> Speakers { get; private set; } = [];
    public event EventHandler? SpeakersChanged;
    public NowPlaying? Current { get; private set; }
    public event EventHandler<NowPlaying?>? CurrentChanged;
    public void Find(params string[] ids) { Speakers = [.. ids.Select(i => new Speaker(i, "Speaker " + i, "", 0, false))]; SpeakersChanged?.Invoke(this, EventArgs.Empty); }
    public void Play(NowPlaying? now) { Current = now; CurrentChanged?.Invoke(this, now); }
    private Task Ask(string what) { Asked.Enqueue(what); return Task.CompletedTask; }
    public Task SelectSpeakerAsync(string speakerId, CancellationToken ct = default) => Ask("join " + speakerId);
    public Task PlayAsync(CancellationToken ct = default) => Ask("play");
    public Task PauseAsync(CancellationToken ct = default) => Ask("pause");
    public Task NextAsync(CancellationToken ct = default) => Ask("next");
    public Task PreviousAsync(CancellationToken ct = default) => Ask("previous");
    public Task SeekAsync(TimeSpan position, CancellationToken ct = default) => Ask($"seek {position.TotalSeconds}");
    public Task SetVolumeAsync(int volume, CancellationToken ct = default) => Ask($"volume {volume}");
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

internal sealed class FakeCovers : ICoverReader
{
    public Task<Lumen.Presentation.Look.CoverColours?> MainColoursAsync(Uri cover, CancellationToken ct = default) => Task.FromResult<Lumen.Presentation.Look.CoverColours?>(new(new Rgb(10, 20, 30), new Rgb(40, 50, 60)));
}

internal sealed class FakePicks : IPicksService
{
    public bool HasKey { get; set; }
    public bool Fails;
    public int Asked;
    public int Count = 8;

    /// <summary>How many pages each list has. Every page after the first has new titles.</summary>
    public int Pages = 1;
    /// <summary>When set, says which requests fail.</summary>
    public Func<PickQuery, int, Exception?>? Breaks;
    /// <summary>When set, a request waits for this first.</summary>
    public Func<PickQuery, Task?>? Holds;
    public readonly ConcurrentQueue<(PickQuery Query, int Page)> Requests = new();

    public async Task<PickPage> GetPageAsync(PickQuery query, int page, CancellationToken ct = default)
    {
        Requests.Enqueue((query, page));
        if (query is { IsTrending: true, IsTv: false } && page == 1) Asked++;
        if (Holds?.Invoke(query) is { } hold) await hold.WaitAsync(ct);
        if (Fails) throw new HttpRequestException("api_key=secret");
        if (Breaks?.Invoke(query, page) is { } error) throw error;
        if (query.IsPopular || page > Pages) return PickPage.Empty;
        if (query.Search.Length > 0)
        {
            return new PickPage(query.IsTv ? [] : [new Pick(99, $"Found: {query.Search}", false, new Uri("https://example.test/p99.jpg"), new Uri("https://example.test/b99.jpg"), "2026", ["Sci-Fi"], 8.1, "Search match", ["Netflix"])], false);
        }
        var picks = Enumerable.Range((page - 1) * Count + 1, Count).Select(i => new Pick(
            i,
            $"Title {i}",
            i % 2 == 0,
            new Uri($"https://example.test/p{i}.jpg"),
            new Uri($"https://example.test/b{i}.jpg"),
            "2026",
            i % 2 == 0 ? ["Drama", "Crime"] : ["Thriller", "Action"],
            7.5,
            $"Overview {i}",
            i % 2 == 0 ? ["Stan"] : ["Netflix"]));
        return new PickPage(picks.Where(p => p.IsTv == query.IsTv
            && (query.GenreList.Count == 0 || p.GenreList.Intersect(query.GenreList).Any())
            && (query.ServiceList.Count == 0 || p.ServiceList.Intersect(query.ServiceList).Any())).ToList(), page < Pages);
    }

    public Task<IReadOnlyList<string>?> GetServicesAsync(int id, bool isTv, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>?>(null);

    public Task<PickDetails?> GetDetailsAsync(int id, bool isTv, string region = "AU", CancellationToken ct = default)
    {
        if (Fails) return Task.FromException<PickDetails?>(new HttpRequestException("down"));
        return Task.FromResult<PickDetails?>(new PickDetails(
            id,
            $"Title {id}",
            isTv,
            new Uri($"https://example.test/b{id}.jpg"),
            new Uri($"https://example.test/p{id}.jpg"),
            "2026",
            isTv ? "2 seasons" : "2 h 4 min",
            "M",
            ["Thriller"],
            7.8,
            "Full synopsis",
            isTv ? "Created by" : "Director",
            "Ines Varga",
            isTv ? "Newest" : "Writer",
            isTv ? "Season 2, 8 episodes" : "Ines Varga",
            "Theo Marchetti",
            "Rated",
            "M",
            [new("Netflix", "Subscription"), new("Apple TV", "Rent or buy")]));
    }

    public Dictionary<string, Uri> Logos = [];
    public Task<IReadOnlyDictionary<string, Uri>> GetServiceLogosAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<string, Uri>>(Logos);

    public int PicturesAsked;
    public Exception? PicturesError;
    public Task<IReadOnlyDictionary<string, Uri>> GetGenrePicturesAsync(CancellationToken ct = default)
    {
        PicturesAsked++;
        if (PicturesError is { } error) return Task.FromException<IReadOnlyDictionary<string, Uri>>(error);
        IReadOnlyDictionary<string, Uri> map = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase)
        {
            ["Action"] = new Uri("https://example.test/genre-action.jpg"),
            ["Thriller"] = new Uri("https://example.test/genre-thriller.jpg"),
            ["Animation"] = new Uri("https://example.test/genre-animation.jpg"),
        };
        return Task.FromResult(map);
    }

    public Task<string?> UseKeyAsync(string key, CancellationToken ct = default)
    {
        HasKey = true;
        return Task.FromResult<string?>(null);
    }

    public void RemoveKey() => HasKey = false;
}

internal sealed class TestApp : IAsyncDisposable
{
    public readonly FakePlaces Places = new();
    public readonly FakeSystem System = new();
    public readonly FakeMusic Music = new();
    public int MusicStarts;
    public StartTimes Times = new(TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(20));
    public readonly FakeUi Ui = new();
    public readonly FakeTime Time = new();
    public readonly FakeBulbs Bulbs = new();
    public IBulbService? LightingBulbs;
    public ILocalBulbSetup? TapoSetup;
    public IReadOnlyList<ILanBulbSetup>? LanSetups;
    public readonly FakeWeather Weather = new();
    public readonly FakeDevice Device = new();
    public FakeSettings Settings = new(new Settings());
    public readonly FakePicks Picks = new();
    public IBackupService? Backup;
    public Lumen.Core.Theming.IThemeStore? Themes;
    public int Checks;
    public AppViewModel App = null!;
    /// <summary>Runs before anything starts, so a test can watch from the beginning.</summary>
    public Action<AppViewModel>? Made;

    public async Task<TestApp> StartAsync()
    {
        App = new AppViewModel(new AppServices(Bulbs, LightingBulbs ?? Bulbs, Weather, Settings, Device, Time, () => Checks++, Places, System, () => { MusicStarts++; return Music; }, new FakeCovers(), Backup: Backup, Picks: Picks, Themes: Themes, TapoSetup: TapoSetup, LanSetups: LanSetups), Ui, Times);
        Made?.Invoke(App);
        // Starting needs the screen thread, so it runs while this waits.
        var starting = App.StartAsync();
        await Ui.UntilAsync(() => App.State != AppState.Starting);
        await starting;
        if (App.State == AppState.Ready) await Ui.UntilAsync(() => Tiles.All(t => t.HasProblem || t.Status != ""));
        return this;
    }

    public static Task<TestApp> WithLightsAsync(int count)
    {
        var test = new TestApp();
        for (var i = 0; i < count; i++) test.Bulbs.Add($"b{i:00}");
        test.Settings = new FakeSettings(new Settings { Lights = [.. Enumerable.Range(0, count).Select(i => new Light($"l{i:00}", $"Light {i}", [$"b{i:00}"]))] });
        return test.StartAsync();
    }

    public IEnumerable<TileViewModel> Tiles => App.Screens.OfType<TilesScreenViewModel>().SelectMany(s => s.Tiles);
    public TileViewModel Tile(string id) => Tiles.First(t => t.Id == id);
    public Task SettledAsync(int sends) => Ui.UntilAsync(() => Bulbs.Sent.Count >= sends);
    public ValueTask DisposeAsync() => App.DisposeAsync();
}
