using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;

namespace Lumen.Presentation.Sample;

internal sealed class SamplePlaces : IPlaceService
{
    private static readonly Place[] Towns = [new("Newcastle", "New South Wales, Australia", 0, 0), new("Newcastle upon Tyne", "England, United Kingdom", 0, 0), new("Sydney", "New South Wales, Australia", 0, 0)];

    public Task<IReadOnlyList<Place>> SearchAsync(string text, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Place>>([.. Towns.Where(t => t.Name.StartsWith(text.Trim(), StringComparison.OrdinalIgnoreCase))]);

    public Task<Place?> FindMeAsync(CancellationToken ct = default) => Task.FromResult<Place?>(Towns[0]);
}

/// <summary>Does nothing at all, so checking a screen can never restart the computer.</summary>
internal sealed class SampleSystem : ISystemControls
{
    public void ChangeNetwork() { }
    public void RestartLumen() { }
    public void Restart() { }
    public void ShutDown() { }
    public void Exit() { }
    public bool StartsWithWindows { get; set; }
}

/// <summary>Never looks for an update. Any key works except "wrong".</summary>
internal sealed class SampleUpdates(int? percent = null) : IUpdates
{
    public string Status { get; private set; } = percent is null ? "Up to date. Checked at 2:05 pm" : $"Building an update, {percent}%";
    /// <summary>100 shows the screen that covers everything.</summary>
    public UpdateProgress? Progress { get; } = percent switch
    {
        null => null,
        >= 100 => new("Installing the new version", 100, IsClosing: true),
        >= 60 => new("Making it fast on this device", percent.Value),
        _ => new("Putting the new version together", percent.Value),
    };
    public void CheckNow() => Changed?.Invoke(this, EventArgs.Empty);
    public bool HasKey { get; private set; } = true;
    public event EventHandler? Changed;

    public Task<string?> UseKeyAsync(string key, CancellationToken ct = default)
    {
        if (key == "wrong") return Task.FromResult<string?>("GitHub did not accept the key");
        Set(true, "Up to date. Checked at 2:05 pm");
        return Task.FromResult<string?>(null);
    }

    public Task<string?> SuggestAsync(string heading, string body, CancellationToken ct = default) =>
        Task.FromResult<string?>(!HasKey ? "Add a GitHub key in Updates first" : null);

    public void RemoveKey() => Set(false, Status);

    public bool HasNews { get; private set; } = true;
    public Task<IReadOnlyList<NewsLine>> NewsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<NewsLine>>(new List<NewsLine> { new("Music", true), new("Tap the album art to fill the screen with it.", false) });
    public void NewsRead() => HasNews = false;

    private void Set(bool hasKey, string status)
    {
        (HasKey, Status) = (hasKey, status);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Two made up songs. Nothing is sent to a speaker.</summary>
internal sealed class SampleMusic(string? state, TimeProvider time, bool isMissing = false) : IMusicService
{
    private readonly Lock _gate = new();
    private int _song;
    private bool _isPlaying = state == "playing";
    private TimeSpan _at = TimeSpan.FromSeconds(88);
    private long _since = time.GetTimestamp();
    private int _volume = 37;

    public IReadOnlyList<Speaker> Speakers { get; } =
        isMissing ? [] : [new("sample-soundbar", "Samsung Soundbar", "", 0, false), new("sample-kitchen", "Kitchen Speaker", "", 0, false), new("sample-all", "Whole Home", "", 0, true)];
    public event EventHandler? SpeakersChanged { add { } remove { } }
    public event EventHandler<NowPlaying?>? CurrentChanged;

    public NowPlaying? Current
    {
        get
        {
            lock (_gate)
            {
                if (state is null) return null;
                return _song == 0
                    ? new("Midnight Highway", "The Velvet Pines", null, new Uri("sample:sunset"), TimeSpan.FromSeconds(228), At(), _isPlaying, _volume)
                    : new("Echoes Across the Quiet Valley", "Clara Chen", null, new Uri("sample:valley"), TimeSpan.FromSeconds(252), At(), _isPlaying, _volume);
            }
        }
    }

    private TimeSpan At() => _isPlaying ? _at + time.GetElapsedTime(_since) : _at;

    private Task Change(Action change)
    {
        lock (_gate)
        {
            _at = At();
            _since = time.GetTimestamp();
            change();
        }
        CurrentChanged?.Invoke(this, Current);
        return Task.CompletedTask;
    }

    public Task SelectSpeakerAsync(string speakerId, CancellationToken ct = default) => Task.CompletedTask;
    public Task PlayAsync(CancellationToken ct = default) => Change(() => _isPlaying = true);
    public Task PauseAsync(CancellationToken ct = default) => Change(() => _isPlaying = false);
    public Task NextAsync(CancellationToken ct = default) => Change(() => (_song, _at) = (1 - _song, TimeSpan.Zero));
    public Task PreviousAsync(CancellationToken ct = default) => NextAsync(ct);
    public Task SeekAsync(TimeSpan position, CancellationToken ct = default) => Change(() => _at = position);
    public Task SetVolumeAsync(int volume, CancellationToken ct = default) => Change(() => _volume = volume);
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Made up titles, to see Movies and TV without a TMDB key. Any key works except "wrong".</summary>
internal sealed class SamplePicks(bool hasKey) : IPicksService
{
    private static readonly IReadOnlyList<Pick> Named =
    [
        new(1, "Nine Fathoms", false, new Uri($"{SampleCovers.Scheme}:valley"), new Uri($"{SampleCovers.Scheme}:valley"),
            "2026", ["Thriller", "Adventure"], 7.8,
            "A salvage diver takes one last job off the coast of Tasmania, and finds that the wreck she was sent to photograph is breathing.",
            ["Netflix", "Apple TV"]),
        new(2, "The Red Tram", false, new Uri($"{SampleCovers.Scheme}:sunset"), new Uri($"{SampleCovers.Scheme}:sunset"),
            "2026", ["Drama", "Crime"], 7.5,
            "One rainy night in the city, the last tram on route 9 carries four strangers who each think they are being followed.",
            ["Stan"]),
        new(3, "Saltbush Road", true, new Uri($"{SampleCovers.Scheme}:sunset"), new Uri($"{SampleCovers.Scheme}:sunset"),
            "2024 to now", ["Crime", "Drama"], 8.3,
            "Two detectives share one ute, one case and nine hundred kilometres of road. Nobody out here has seen anything.",
            ["Stan", "Binge"]),
        new(4, "Paper Lanterns", false, new Uri($"{SampleCovers.Scheme}:valley"), new Uri($"{SampleCovers.Scheme}:valley"),
            "2025", ["Animation", "Family"], 8.1,
            "A girl and her dog follow a drifting lantern across a sleeping harbour town to bring home a lost voice.",
            ["Disney+", "ABC iview"]),
        new(5, "Station Nine", true, new Uri($"{SampleCovers.Scheme}:valley"), new Uri($"{SampleCovers.Scheme}:valley"),
            "2025", ["Sci-Fi", "Thriller"], 7.9,
            "An Antarctic research crew loses contact with Hobart the same week a second aurora appears on the radar.",
            ["Netflix", "Prime Video"]),
        new(6, "Neon for Beginners", false, new Uri($"{SampleCovers.Scheme}:sunset"), new Uri($"{SampleCovers.Scheme}:sunset"),
            "2026", ["Comedy", "Sci-Fi"], 7.2,
            "Three signmakers accidentally wire an old arcade marquee into a city-wide network.",
            ["Netflix", "SBS On Demand"]),
    ];

    public bool HasKey { get; private set; } = hasKey;

    private const int PerPage = 20;
    private static readonly string[] Firsts = ["Harbour", "Copper", "Midnight", "Paper", "Winter", "Glass", "Hollow", "Velvet", "Seventh", "Saltwater", "Northern", "Quiet"];
    private static readonly string[] Lasts = ["Line", "Garden", "Signal", "Orchard", "Station", "Letters", "Tide", "Parade", "Compass", "Kitchen", "Mountain", "Radio", "Ferry", "Engine", "Weather"];

    /// <summary>Enough to scroll through several pages of each kind and of each genre.</summary>
    private static readonly IReadOnlyList<Pick> Items = [.. Named, .. Firsts.SelectMany((first, i) => Lasts.Select((last, j) => Make(i * Lasts.Length + j, $"{first} {last}")))];

    private static Pick Make(int n, string title)
    {
        var picture = new Uri($"{SampleCovers.Scheme}:{(n % 3 == 0 ? "valley" : "sunset")}");
        var genres = MovieGenres.All;
        var services = StreamingServices.All;
        // The kind changes every title and the genre every second one, so each genre has both kinds.
        return new Pick(100 + n, title, n % 2 == 1, picture, picture, $"{2026 - n % 12}",
            [genres[n / 2 % genres.Count], genres[(n / 2 + 5) % genres.Count]], 6 + n % 30 / 10.0,
            "A made up title, to see how a long list looks.", [services[n % services.Count], services[(n + 3) % services.Count]]);
    }

    public async Task<PickPage> GetPageAsync(PickQuery query, int page, CancellationToken ct = default)
    {
        if (!HasKey || query.IsPopular) return PickPage.Empty;
        // Long enough to see that more is loading.
        if (page > 3) await Task.Delay(TimeSpan.FromMilliseconds(400), ct).ConfigureAwait(false);
        var found = Items.Where(p => p.IsTv == query.IsTv
            && p.Title.Contains(query.Search, StringComparison.OrdinalIgnoreCase)
            && (query.GenreList.Count == 0 || p.GenreList.Intersect(query.GenreList).Any())
            && (query.ServiceList.Count == 0 || p.ServiceList.Intersect(query.ServiceList).Any())).ToList();
        return new PickPage(found.Skip((page - 1) * PerPage).Take(PerPage).ToList(), found.Count > page * PerPage);
    }

    public Task<IReadOnlyList<string>?> GetServicesAsync(int id, bool isTv, CancellationToken ct = default) =>
        Task.FromResult(Items.FirstOrDefault(p => p.Id == id && p.IsTv == isTv)?.Services);

    public Task<PickDetails?> GetDetailsAsync(int id, bool isTv, string region = "AU", CancellationToken ct = default)
    {
        var pick = Items.FirstOrDefault(p => p.Id == id);
        if (!HasKey || pick is null) return Task.FromResult<PickDetails?>(null);
        var details = pick.IsTv
            ? new PickDetails(
                pick.Id, pick.Title, true, pick.Backdrop, pick.Poster, pick.Year, "3 seasons", "M", pick.GenreList, pick.Rating, pick.Overview,
                "Created by", "Priya Holloway", "Newest", "Season 3, 8 episodes of 48 min", "Cam Duarte, Lorna Fisk", "Next", "Thursday",
                [new("Stan", "Subscription"), new("Binge", "Subscription")])
            : new PickDetails(
                pick.Id, pick.Title, false, pick.Backdrop, pick.Poster, pick.Year, "2 h 4 min", "M", pick.GenreList, pick.Rating, pick.Overview,
                "Director", "Ines Varga", "Writer", "Ines Varga", "Theo Marchetti, Akosua Bell", "Rated", "M, strong themes",
                [new("Netflix", "Subscription"), new("Apple TV", "Rent or buy"), new("Prime Video", "Rent or buy")]);
        return Task.FromResult<PickDetails?>(details);
    }

    // The spare logos stand in.
    public Task<IReadOnlyDictionary<string, Uri>> GetServiceLogosAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<string, Uri>>(new Dictionary<string, Uri>());

    public Task<IReadOnlyDictionary<string, Uri>> GetGenrePicturesAsync(CancellationToken ct = default)
    {
        var map = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        if (!HasKey) return Task.FromResult<IReadOnlyDictionary<string, Uri>>(map);
        var i = 0;
        foreach (var g in MovieGenres.All)
        {
            map[g] = new Uri($"{SampleCovers.Scheme}:{(i++ % 2 == 0 ? "valley" : "sunset")}");
        }
        return Task.FromResult<IReadOnlyDictionary<string, Uri>>(map);
    }

    public Task<string?> UseKeyAsync(string key, CancellationToken ct = default)
    {
        if (key == "wrong") return Task.FromResult<string?>("TMDB did not accept the key");
        HasKey = true;
        return Task.FromResult<string?>(null);
    }

    public void RemoveKey() => HasKey = false;
}

/// <summary>Simple shapes standing in for album covers.</summary>
public sealed class SampleCovers : ICoverReader
{
    public const string Scheme = "sample";

    public Task<CoverColours?> MainColoursAsync(Uri cover, CancellationToken ct = default) => Task.FromResult(MainColour.Of(Draw(cover, 64)));

    /// <summary>Blue, green, red, alpha for each pixel of a square.</summary>
    public static byte[] Draw(Uri cover, int size)
    {
        var isValley = cover.AbsolutePath.Contains("valley", StringComparison.Ordinal);
        var pixels = new byte[size * size * 4];
        for (var row = 0; row < size; row++)
        {
            for (var column = 0; column < size; column++)
            {
                double x = (column + 0.5) / size, y = (row + 0.5) / size;
                var c = isValley ? Valley(x, y) : Sunset(x, y);
                var i = (row * size + column) * 4;
                (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (c.B, c.G, c.R, 255);
            }
        }
        return pixels;
    }

    private static Rgb Sunset(double x, double y)
    {
        if (y > 0.54)
        {
            var hill = 0.54 + 0.1 * Math.Pow(2 * x - 1, 2);
            if (y < hill) return new(0x59, 0x1E, 0x27);
            var half = 0.02 + (y - 0.54) * 0.35;
            if (Math.Abs(x - 0.5) < 0.012) return new(0x2A, 0x11, 0x1B);
            return Math.Abs(x - 0.5) < half ? new(0xD3, 0x7F, 0x3C) : new(0x2A, 0x11, 0x1B);
        }
        if (Math.Pow(x - 0.5, 2) + Math.Pow(y - 0.37, 2) < 0.0441) return new(0xF5, 0xB9, 0x45);
        var t = Math.Clamp((x + y) / 1.5, 0, 1);
        return t < 0.5 ? Mix(new(0x2A, 0x11, 0x1B), new(0x8F, 0x28, 0x22), t * 2) : Mix(new(0x8F, 0x28, 0x22), new(0xD9, 0x68, 0x24), t * 2 - 1);
    }

    private static Rgb Valley(double x, double y)
    {
        if (y > 0.66 + 0.5 * Math.Pow(x - 0.85, 2)) return new(0x4D, 0x99, 0x80);
        if (y > 0.55 + 0.4 * Math.Pow(x - 0.3, 2)) return new(0x7A, 0xCB, 0xA6);
        if (Math.Pow(x - 0.64, 2) + Math.Pow(y - 0.35, 2) < 0.0676) return new(0xFF, 0xF2, 0xB8);
        return Mix(new(0xF2, 0xF7, 0xE2), new(0x8E, 0xDA, 0xC8), Math.Clamp((x + y) / 1.4, 0, 1));
    }

    private static Rgb Mix(Rgb a, Rgb b, double t) =>
        new((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}