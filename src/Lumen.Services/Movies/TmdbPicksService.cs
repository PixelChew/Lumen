using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lumen.Core;

namespace Lumen.Services.Movies;

/// <summary>
/// Popular movies and TV shows, search, and title profiles from The Movie Database (TMDB).
/// The key is kept in the secret store and is never logged.
/// </summary>
public sealed class TmdbPicksService : IPicksService
{
    private const string SecretName = "tmdb-key";
    private const string ApiBase = "https://api.themoviedb.org/3/";
    private const string Posters = "https://image.tmdb.org/t/p/w342";
    private const string Backdrops = "https://image.tmdb.org/t/p/w1280";
    private const string ServiceLogos = "https://image.tmdb.org/t/p/w154";
    private const string Refused = "Invalid TMDB key";
    /// <summary>TMDB refuses any page after this one.</summary>
    private const int LastPage = 500;

    // TMDB numbers movie and TV genres differently, and joins some of them for TV.
    private static readonly Dictionary<int, string[]> GenreNames = new()
    {
        [28] = ["Action"],
        [10759] = ["Action", "Adventure"],
        [12] = ["Adventure"],
        [16] = ["Animation"],
        [35] = ["Comedy"],
        [80] = ["Crime"],
        [99] = ["Documentary"],
        [18] = ["Drama"],
        [10751] = ["Family"],
        [10762] = ["Family"],
        [27] = ["Horror"],
        [10749] = ["Romance"],
        [878] = ["Sci-Fi"],
        [10765] = ["Sci-Fi"],
        [53] = ["Thriller"],
        [9648] = ["Thriller"],
    };

    private static readonly Dictionary<string, int[]> MovieGenreIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Action"] = [28],
        ["Adventure"] = [12],
        ["Animation"] = [16],
        ["Comedy"] = [35],
        ["Crime"] = [80],
        ["Documentary"] = [99],
        ["Drama"] = [18],
        ["Family"] = [10751],
        ["Horror"] = [27],
        ["Romance"] = [10749],
        ["Sci-Fi"] = [878],
        ["Thriller"] = [53],
    };

    private static readonly Dictionary<string, int[]> TvGenreIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Action"] = [10759],
        ["Adventure"] = [10759],
        ["Animation"] = [16],
        ["Comedy"] = [35],
        ["Crime"] = [80],
        ["Documentary"] = [99],
        ["Drama"] = [18],
        ["Family"] = [10751, 10762],
        ["Sci-Fi"] = [10765],
        ["Thriller"] = [9648],
    };

    /// <summary>TMDB has no TV genre for these, but it does tag the shows with a keyword.</summary>
    private static readonly Dictionary<string, int> TvKeywordIds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Horror"] = 315058,
        ["Romance"] = 9840,
    };

    private readonly HttpClient _web;
    private readonly ISecretStore _secrets;
    private volatile bool _hasKey;
    /// <summary>The streaming services TMDB knows here, for "movie" and for "tv". They hardly ever change.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<TmdbProvider>> _providers = new();
    private static readonly TimeSpan ServicesKeptFor = TimeSpan.FromHours(6);
    private readonly ConcurrentDictionary<(int Id, bool IsTv), (IReadOnlyList<string> Services, long At)> _services = new();

    public TmdbPicksService(HttpClient web, ISecretStore secrets)
    {
        _web = web;
        _secrets = secrets;
        _hasKey = ReadKeySafe() is { Length: > 0 };
    }

    public bool HasKey => _hasKey;

    public async Task<PickPage> GetPageAsync(PickQuery query, int page, CancellationToken ct = default)
    {
        if (page is < 1 or > LastPage || ReadKeySafe() is not { Length: > 0 } key) return PickPage.Empty;
        var kind = query.IsTv ? "tv" : "movie";
        var search = query.Search.Trim();
        if (search.Length > 0)
        {
            var found = await FetchPageAsync($"{ApiBase}search/{kind}?language=en-US&include_adult=false&query={Uri.EscapeDataString(search)}&page={page}", query.IsTv, page, key, ct).ConfigureAwait(false);
            // A search cannot be narrowed by TMDB, so that is done here.
            IReadOnlyList<Pick> picks = query.GenreList.Count == 0
                ? found.Picks
                : [.. found.Picks.Where(p => p.GenreList.Intersect(query.GenreList, StringComparer.OrdinalIgnoreCase).Any())];
            if (query.ServiceList.Count > 0)
            {
                picks = [.. (await WithServicesAsync(picks, key, ct).ConfigureAwait(false))
                    // Null means TMDB could not say, so the title stays.
                    .Where(p => p.Services is null || p.ServiceList.Intersect(query.ServiceList, StringComparer.OrdinalIgnoreCase).Any())];
            }
            return found with { Picks = picks };
        }
        if (query.IsTrending) return await FetchPageAsync($"{ApiBase}trending/{kind}/week?language=en-US&page={page}", query.IsTv, page, key, ct).ConfigureAwait(false);

        var narrow = "";
        if (query.ServiceList.Count > 0)
        {
            var ids = (await FetchProvidersAsync(kind, key, ct).ConfigureAwait(false))
                .Where(p => p.Id > 0 && query.ServiceList.Contains(NormalizeProvider(p.Name), StringComparer.OrdinalIgnoreCase))
                .Select(p => p.Id).Distinct().ToList();
            if (ids.Count == 0) return PickPage.Empty;
            narrow = $"&watch_region=AU&with_watch_monetization_types=flatrate%7Cfree&with_watch_providers={AnyOf(ids)}";
        }
        var pages = await Task.WhenAll(GenreParts(query).Select(part => FetchPageAsync(
            $"{ApiBase}discover/{kind}?language=en-US&include_adult=false&sort_by=popularity.desc{part}{narrow}&page={page}", query.IsTv, page, key, ct))).ConfigureAwait(false);
        return pages.Length == 1 ? pages[0] : new PickPage([.. pages.SelectMany(p => p.Picks).DistinctBy(p => p.Id)], pages.Any(p => p.HasMore));
    }

    /// <summary>How TMDB is asked for the chosen genres. Genres and keywords cannot be joined with "or", so each is its own request.</summary>
    private static List<string> GenreParts(PickQuery query)
    {
        if (query.GenreList.Count == 0) return [""];
        var parts = new List<string>(2);
        var known = query.IsTv ? TvGenreIds : MovieGenreIds;
        var genres = query.GenreList.SelectMany(g => known.GetValueOrDefault(g) ?? []).Distinct().ToList();
        if (genres.Count > 0) parts.Add($"&with_genres={AnyOf(genres)}");
        var keywords = query.IsTv ? query.GenreList.Where(TvKeywordIds.ContainsKey).Select(g => TvKeywordIds[g]).ToList() : [];
        if (keywords.Count > 0) parts.Add($"&with_keywords={AnyOf(keywords)}");
        return parts;
    }

    private static string AnyOf(IEnumerable<int> ids) => string.Join("%7C", ids);

    public async Task<IReadOnlyList<string>?> GetServicesAsync(int id, bool isTv, CancellationToken ct = default) =>
        id > 0 && ReadKeySafe() is { Length: > 0 } key ? await FindServicesAsync(id, isTv, key, ct).ConfigureAwait(false) : null;

    /// <summary>TMDB's search does not say where a title streams, so each title is asked about, a few at a time.</summary>
    private async Task<IReadOnlyList<Pick>> WithServicesAsync(IReadOnlyList<Pick> picks, string key, CancellationToken ct)
    {
        using var few = new SemaphoreSlim(6);
        return await Task.WhenAll(picks.Select(async pick =>
        {
            await few.WaitAsync(ct).ConfigureAwait(false);
            try { return pick with { Services = await FindServicesAsync(pick.Id, pick.IsTv, key, ct).ConfigureAwait(false) }; }
            finally { few.Release(); }
        })).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<string>?> FindServicesAsync(int id, bool isTv, string key, CancellationToken ct)
    {
        if (_services.TryGetValue((id, isTv), out var kept) && Environment.TickCount64 - kept.At < ServicesKeptFor.TotalMilliseconds) return kept.Services;
        try
        {
            using var request = BuildRequest($"{ApiBase}{(isTv ? "tv" : "movie")}/{id}/watch/providers", key);
            using var response = await _web.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            var found = await JsonSerializer.DeserializeAsync(stream, TmdbJsonContext.Default.TmdbWatchProviders, ct).ConfigureAwait(false);
            if (found?.Results is not { } regions) return null;
            // Only what is included here. Renting is not one of your services, and another country's list is no help.
            IReadOnlyList<string> services = regions.TryGetValue("AU", out var here)
                ? [.. (here.Flatrate ?? []).Concat(here.Free ?? []).Select(p => NormalizeProvider(p.Name)).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]
                : [];
            _services[(id, isTv)] = (services, Environment.TickCount64);
            return services;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        // Not knowing where one title streams must not lose the list.
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException) { return null; }
    }

    public async Task<PickDetails?> GetDetailsAsync(int id, bool isTv, string region = "AU", CancellationToken ct = default)
    {
        if (id <= 0 || ReadKeySafe() is not { Length: > 0 } key) return null;
        var path = isTv
            ? $"{ApiBase}tv/{id}?language=en-US&append_to_response=credits,content_ratings,watch/providers"
            : $"{ApiBase}movie/{id}?language=en-US&append_to_response=credits,release_dates,watch/providers";

        using var request = BuildRequest(path, key);
        using var response = await _web.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);

        if (isTv)
        {
            var tv = await JsonSerializer.DeserializeAsync(stream, TmdbJsonContext.Default.TmdbTvDetails, ct).ConfigureAwait(false);
            return tv is null ? null : ToTvDetails(tv, region);
        }

        var movie = await JsonSerializer.DeserializeAsync(stream, TmdbJsonContext.Default.TmdbMovieDetails, ct).ConfigureAwait(false);
        return movie is null ? null : ToMovieDetails(movie, region);
    }

    /// <summary>The well known title whose artwork stands for each genre. Fixed, so the tiles do not change with what is popular.</summary>
    private static readonly (string Genre, bool IsTv, int TmdbId)[] GenreExamples =
    [
        ("Action", false, 37724),       // Skyfall (007)
        ("Adventure", false, 85),       // Raiders of the Lost Ark
        ("Animation", true, 15260),     // Adventure Time
        ("Comedy", true, 2316),         // The Office (US)
        ("Crime", true, 1396),          // Breaking Bad
        ("Documentary", true, 1044),    // Planet Earth
        ("Drama", false, 13),           // Forrest Gump
        ("Family", false, 671),         // Harry Potter and the Philosopher's Stone
        ("Horror", false, 9552),        // The Exorcist
        ("Romance", false, 597),        // Titanic
        ("Sci-Fi", false, 11),          // Star Wars
        ("Thriller", false, 694),       // The Shining
    ];

    public async Task<IReadOnlyDictionary<string, Uri>> GetGenrePicturesAsync(CancellationToken ct = default)
    {
        var results = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        if (ReadKeySafe() is not { Length: > 0 } key) return results;
        var tasks = GenreExamples.Select(async example =>
        {
            var url = $"{ApiBase}{(example.IsTv ? "tv" : "movie")}/{example.TmdbId}?language=en-US";
            try
            {
                using var request = BuildRequest(url, key);
                using var response = await _web.SendAsync(request, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode) return (example.Genre, Picture: (Uri?)null);
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var art = await JsonSerializer.DeserializeAsync(stream, TmdbJsonContext.Default.TmdbArtwork, ct).ConfigureAwait(false);
                return (example.Genre, Picture: TryImage(Backdrops, art?.BackdropPath));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            // One missing picture must not lose the others.
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or IOException)
            {
                return (example.Genre, Picture: (Uri?)null);
            }
        });
        foreach (var (genre, picture) in await Task.WhenAll(tasks).ConfigureAwait(false))
        {
            if (picture is not null) results[genre] = picture;
        }
        return results;
    }

    public async Task<IReadOnlyDictionary<string, Uri>> GetServiceLogosAsync(CancellationToken ct = default)
    {
        var logos = new Dictionary<string, Uri>(StringComparer.OrdinalIgnoreCase);
        if (ReadKeySafe() is not { Length: > 0 } key) return logos;
        var lists = await Task.WhenAll(FetchProvidersAsync("movie", key, ct), FetchProvidersAsync("tv", key, ct)).ConfigureAwait(false);
        // One service can be listed several ways, such as "Paramount+ Amazon Channel". The shortest name is the service itself.
        foreach (var provider in lists.SelectMany(l => l).OrderBy(p => p.Name?.Length ?? 0))
        {
            var name = NormalizeProvider(provider.Name);
            if (name.Length > 0 && TryImage(ServiceLogos, provider.LogoPath) is { } logo) logos.TryAdd(name, logo);
        }
        return logos;
    }

    private async Task<IReadOnlyList<TmdbProvider>> FetchProvidersAsync(string kind, string key, CancellationToken ct)
    {
        if (_providers.TryGetValue(kind, out var kept)) return kept;
        using var request = BuildRequest($"{ApiBase}watch/providers/{kind}?language=en-US&watch_region=AU", key);
        using var response = await _web.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var list = await JsonSerializer.DeserializeAsync(stream, TmdbJsonContext.Default.TmdbProviderList, ct).ConfigureAwait(false);
        if (list?.Results is not { Count: > 0 } found) return [];
        _providers[kind] = found;
        return found;
    }

    public async Task<string?> UseKeyAsync(string key, CancellationToken ct = default)
    {
        key = key.Trim();
        // Anything else cannot be a key, and could not be sent.
        if (key.Length == 0 || !key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) return Refused;
        try { await FetchPageAsync($"{ApiBase}trending/movie/week?language=en-US", isTv: false, 1, key, ct).ConfigureAwait(false); }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) { return Refused; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            return "Couldn't reach TMDB";
        }
        try
        {
            _secrets.Write(SecretName, key);
            _hasKey = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return "Couldn't save key";
        }
        return null;
    }

    public void RemoveKey()
    {
        try
        {
            _secrets.Delete(SecretName);
            _hasKey = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Movies", "Could not remove the TMDB key", e);
        }
    }

    private string? ReadKeySafe()
    {
        try { return _secrets.Read(SecretName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { return null; }
    }

    private static HttpRequestMessage BuildRequest(string url, string key)
    {
        // TMDB gives out two kinds: a short API key and a long read access token. Either works.
        var isShort = key.Length == 32;
        var sep = url.Contains('?') ? "&" : "?";
        var request = new HttpRequestMessage(HttpMethod.Get, isShort ? $"{url}{sep}api_key={key}" : url);
        if (!isShort) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return request;
    }

    private async Task<PickPage> FetchPageAsync(string url, bool isTv, int number, string key, CancellationToken ct)
    {
        using var request = BuildRequest(url, key);
        using var response = await _web.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var page = await JsonSerializer.DeserializeAsync(stream, TmdbJsonContext.Default.TmdbPage, ct).ConfigureAwait(false);
        return new PickPage([.. (page?.Results ?? []).Select(r => ToPick(r, isTv)).OfType<Pick>()], number < Math.Min(page?.TotalPages ?? 0, LastPage));
    }

    /// <summary>Null for adult titles, and anything without a name or any picture.</summary>
    private static Pick? ToPick(TmdbResult result, bool isTv)
    {
        if (result.Adult) return null;
        var title = isTv ? result.Name : result.Title;
        if (string.IsNullOrWhiteSpace(title)) return null;
        var poster = TryImage(Posters, result.PosterPath);
        var backdrop = TryImage(Backdrops, result.BackdropPath);
        if (poster is null && backdrop is null) return null;

        var date = isTv ? result.FirstAirDate : result.ReleaseDate;
        var year = date is { Length: >= 4 } ? date[..4] : "";
        var genres = (result.GenreIds ?? [])
            .SelectMany(id => GenreNames.GetValueOrDefault(id) ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new Pick(
            result.Id,
            title,
            isTv,
            poster,
            backdrop,
            year,
            genres,
            result.VoteAverage,
            result.Overview ?? "",
            Popularity: result.Popularity);
    }

    private static PickDetails ToMovieDetails(TmdbMovieDetails m, string region)
    {
        var year = m.ReleaseDate is { Length: >= 4 } ? m.ReleaseDate[..4] : "";
        var runtime = FormatRuntime(m.Runtime);
        var genres = (m.Genres ?? []).Select(g => NormalizeGenre(g.Name)).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var director = JoinNames(m.Credits?.Crew?.Where(c => c.Job == "Director").Select(c => c.Name));
        var writer = JoinNames(m.Credits?.Crew?.Where(c => c.Job is "Writer" or "Screenplay").Select(c => c.Name));
        var cast = JoinNames(m.Credits?.Cast?.Take(3).Select(c => c.Name));
        var cert = FindMovieCertification(m.ReleaseDates?.Results, region);
        var watch = ExtractWatchOptions(m.WatchProviders?.Results, region);

        return new PickDetails(
            m.Id,
            m.Title ?? "",
            false,
            TryImage(Backdrops, m.BackdropPath),
            TryImage(Posters, m.PosterPath),
            year,
            runtime,
            cert,
            genres,
            m.VoteAverage,
            m.Overview ?? "",
            director.Length > 0 ? "Director" : null,
            director.Length > 0 ? director : null,
            writer.Length > 0 ? "Writer" : null,
            writer.Length > 0 ? writer : null,
            cast.Length > 0 ? cast : null,
            cert.Length > 0 ? "Rated" : null,
            cert.Length > 0 ? cert : null,
            watch);
    }

    private static PickDetails ToTvDetails(TmdbTvDetails t, string region)
    {
        var startYear = t.FirstAirDate is { Length: >= 4 } ? t.FirstAirDate[..4] : "";
        var year = startYear.Length == 0 ? ""
            : t.InProduction ? $"{startYear} to now"
            : t.LastAirDate is { Length: >= 4 } end && end[..4] != startYear ? $"{startYear} to {end[..4]}"
            : startYear;
        var seasons = t.NumberOfSeasons > 0 ? $"{t.NumberOfSeasons} {(t.NumberOfSeasons == 1 ? "season" : "seasons")}" : "";
        var genres = (t.Genres ?? []).Select(g => NormalizeGenre(g.Name)).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var creators = JoinNames(t.CreatedBy?.Select(c => c.Name));
        var cast = JoinNames(t.Credits?.Cast?.Take(3).Select(c => c.Name));
        var cert = FindTvCertification(t.ContentRatings?.Results, region);
        var watch = ExtractWatchOptions(t.WatchProviders?.Results, region);

        string? newest = null;
        if (t.Seasons is { Count: > 0 })
        {
            var latest = t.Seasons.Where(s => s.SeasonNumber > 0).OrderByDescending(s => s.SeasonNumber).FirstOrDefault();
            if (latest is not null && latest.EpisodeCount > 0)
            {
                var epRun = t.EpisodeRunTime is { Count: > 0 } && t.EpisodeRunTime[0] > 0 ? $" of {t.EpisodeRunTime[0]} min" : "";
                newest = $"Season {latest.SeasonNumber}, {latest.EpisodeCount} episodes{epRun}";
            }
        }
        var next = t.NextEpisodeToAir?.AirDate is { Length: > 0 } nextDate ? nextDate : null;

        return new PickDetails(
            t.Id,
            t.Name ?? "",
            true,
            TryImage(Backdrops, t.BackdropPath),
            TryImage(Posters, t.PosterPath),
            year,
            seasons,
            cert,
            genres,
            t.VoteAverage,
            t.Overview ?? "",
            creators.Length > 0 ? "Created by" : null,
            creators.Length > 0 ? creators : null,
            newest is not null ? "Newest" : null,
            newest,
            cast.Length > 0 ? cast : null,
            next is not null ? "Next" : null,
            next,
            watch);
    }

    private static string FormatRuntime(int? minutes)
    {
        if (minutes is null or <= 0) return "";
        var h = minutes.Value / 60;
        var m = minutes.Value % 60;
        return h == 0 ? $"{m} min" : m == 0 ? $"{h} h" : $"{h} h {m} min";
    }

    private static string NormalizeGenre(string? name) => name switch
    {
        null or "" => "",
        "Science Fiction" or "Sci-Fi & Fantasy" => "Sci-Fi",
        "Action & Adventure" => "Action",
        _ => name.Trim(),
    };

    private static string JoinNames(IEnumerable<string?>? names) =>
        names is null ? "" : string.Join(", ", names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!.Trim()).Distinct().Take(3));

    private static string FindMovieCertification(IReadOnlyList<TmdbReleaseCountry>? results, string region)
    {
        if (results is null) return "";
        var country = results.FirstOrDefault(r => string.Equals(r.Iso, region, StringComparison.OrdinalIgnoreCase))
            ?? results.FirstOrDefault(r => string.Equals(r.Iso, "US", StringComparison.OrdinalIgnoreCase));
        return country?.ReleaseDates?.Select(d => d.Certification?.Trim()).FirstOrDefault(c => !string.IsNullOrEmpty(c)) ?? "";
    }

    private static string FindTvCertification(IReadOnlyList<TmdbContentRating>? results, string region)
    {
        if (results is null) return "";
        var country = results.FirstOrDefault(r => string.Equals(r.Iso, region, StringComparison.OrdinalIgnoreCase))
            ?? results.FirstOrDefault(r => string.Equals(r.Iso, "US", StringComparison.OrdinalIgnoreCase));
        return country?.Rating?.Trim() ?? "";
    }

    private static IReadOnlyList<WatchOption> ExtractWatchOptions(Dictionary<string, TmdbWatchRegion>? regions, string region)
    {
        if (regions is null) return [];
        if (!regions.TryGetValue(region, out var entry) && !regions.TryGetValue("AU", out entry) && !regions.TryGetValue("US", out entry))
            return [];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<WatchOption>();
        void AddRange(IReadOnlyList<TmdbProvider>? providers, string kind)
        {
            if (providers is null) return;
            foreach (var p in providers)
            {
                var name = NormalizeProvider(p.Name);
                if (name.Length > 0 && seen.Add(name)) list.Add(new WatchOption(name, kind, TryImage(ServiceLogos, p.LogoPath)));
            }
        }
        AddRange(entry.Flatrate, "Subscription");
        AddRange(entry.Free, "Free");
        AddRange(entry.Rent, "Rent or buy");
        AddRange(entry.Buy, "Rent or buy");
        return list;
    }

    private static string NormalizeProvider(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var trimmed = name.Trim();
        if (trimmed.Contains("Netflix", StringComparison.OrdinalIgnoreCase)) return "Netflix";
        if (trimmed.Contains("Amazon Prime", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("Prime Video", StringComparison.OrdinalIgnoreCase)) return "Prime Video";
        if (trimmed.Contains("Apple TV", StringComparison.OrdinalIgnoreCase)) return "Apple TV";
        if (trimmed.Contains("Disney", StringComparison.OrdinalIgnoreCase)) return "Disney+";
        if (trimmed.Contains("Paramount", StringComparison.OrdinalIgnoreCase)) return "Paramount+";
        if (trimmed.Contains("BINGE", StringComparison.OrdinalIgnoreCase)) return "Binge";
        if (trimmed.Contains("Max", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("HBO", StringComparison.OrdinalIgnoreCase)) return "HBO Max";
        return trimmed;
    }

    private static Uri? TryImage(string prefix, string? path) =>
        path is ['/', ..] && Uri.TryCreate(prefix + path, UriKind.Absolute, out var uri) ? uri : null;
}

internal sealed record TmdbPage(
    [property: JsonPropertyName("results")] IReadOnlyList<TmdbResult>? Results,
    [property: JsonPropertyName("total_pages")] int TotalPages);

internal sealed record TmdbArtwork([property: JsonPropertyName("backdrop_path")] string? BackdropPath);

internal sealed record TmdbResult(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("poster_path")] string? PosterPath,
    [property: JsonPropertyName("backdrop_path")] string? BackdropPath,
    [property: JsonPropertyName("release_date")] string? ReleaseDate,
    [property: JsonPropertyName("first_air_date")] string? FirstAirDate,
    [property: JsonPropertyName("genre_ids")] IReadOnlyList<int>? GenreIds,
    [property: JsonPropertyName("vote_average")] double VoteAverage,
    [property: JsonPropertyName("overview")] string? Overview,
    [property: JsonPropertyName("adult")] bool Adult,
    [property: JsonPropertyName("popularity")] double Popularity);

internal sealed record TmdbNamed([property: JsonPropertyName("name")] string? Name);
internal sealed record TmdbCrew([property: JsonPropertyName("name")] string? Name, [property: JsonPropertyName("job")] string? Job);
internal sealed record TmdbCredits(
    [property: JsonPropertyName("cast")] IReadOnlyList<TmdbNamed>? Cast,
    [property: JsonPropertyName("crew")] IReadOnlyList<TmdbCrew>? Crew);
internal sealed record TmdbReleaseDate([property: JsonPropertyName("certification")] string? Certification);
internal sealed record TmdbReleaseCountry(
    [property: JsonPropertyName("iso_3166_1")] string? Iso,
    [property: JsonPropertyName("release_dates")] IReadOnlyList<TmdbReleaseDate>? ReleaseDates);
internal sealed record TmdbReleaseDates([property: JsonPropertyName("results")] IReadOnlyList<TmdbReleaseCountry>? Results);
internal sealed record TmdbContentRating(
    [property: JsonPropertyName("iso_3166_1")] string? Iso,
    [property: JsonPropertyName("rating")] string? Rating);
internal sealed record TmdbContentRatings([property: JsonPropertyName("results")] IReadOnlyList<TmdbContentRating>? Results);
internal sealed record TmdbProvider(
    [property: JsonPropertyName("provider_name")] string? Name,
    [property: JsonPropertyName("logo_path")] string? LogoPath,
    [property: JsonPropertyName("provider_id")] int Id = 0);
internal sealed record TmdbProviderList([property: JsonPropertyName("results")] IReadOnlyList<TmdbProvider>? Results);
internal sealed record TmdbWatchRegion(
    [property: JsonPropertyName("flatrate")] IReadOnlyList<TmdbProvider>? Flatrate,
    [property: JsonPropertyName("free")] IReadOnlyList<TmdbProvider>? Free,
    [property: JsonPropertyName("rent")] IReadOnlyList<TmdbProvider>? Rent,
    [property: JsonPropertyName("buy")] IReadOnlyList<TmdbProvider>? Buy);
internal sealed record TmdbWatchProviders([property: JsonPropertyName("results")] Dictionary<string, TmdbWatchRegion>? Results);
internal sealed record TmdbSeason(
    [property: JsonPropertyName("season_number")] int SeasonNumber,
    [property: JsonPropertyName("episode_count")] int EpisodeCount);
internal sealed record TmdbEpisode([property: JsonPropertyName("air_date")] string? AirDate);

internal sealed record TmdbMovieDetails(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("backdrop_path")] string? BackdropPath,
    [property: JsonPropertyName("poster_path")] string? PosterPath,
    [property: JsonPropertyName("release_date")] string? ReleaseDate,
    [property: JsonPropertyName("runtime")] int? Runtime,
    [property: JsonPropertyName("genres")] IReadOnlyList<TmdbNamed>? Genres,
    [property: JsonPropertyName("vote_average")] double VoteAverage,
    [property: JsonPropertyName("overview")] string? Overview,
    [property: JsonPropertyName("credits")] TmdbCredits? Credits,
    [property: JsonPropertyName("release_dates")] TmdbReleaseDates? ReleaseDates,
    [property: JsonPropertyName("watch/providers")] TmdbWatchProviders? WatchProviders);

internal sealed record TmdbTvDetails(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("backdrop_path")] string? BackdropPath,
    [property: JsonPropertyName("poster_path")] string? PosterPath,
    [property: JsonPropertyName("first_air_date")] string? FirstAirDate,
    [property: JsonPropertyName("last_air_date")] string? LastAirDate,
    [property: JsonPropertyName("in_production")] bool InProduction,
    [property: JsonPropertyName("number_of_seasons")] int NumberOfSeasons,
    [property: JsonPropertyName("episode_run_time")] IReadOnlyList<int>? EpisodeRunTime,
    [property: JsonPropertyName("genres")] IReadOnlyList<TmdbNamed>? Genres,
    [property: JsonPropertyName("vote_average")] double VoteAverage,
    [property: JsonPropertyName("overview")] string? Overview,
    [property: JsonPropertyName("created_by")] IReadOnlyList<TmdbNamed>? CreatedBy,
    [property: JsonPropertyName("seasons")] IReadOnlyList<TmdbSeason>? Seasons,
    [property: JsonPropertyName("next_episode_to_air")] TmdbEpisode? NextEpisodeToAir,
    [property: JsonPropertyName("credits")] TmdbCredits? Credits,
    [property: JsonPropertyName("content_ratings")] TmdbContentRatings? ContentRatings,
    [property: JsonPropertyName("watch/providers")] TmdbWatchProviders? WatchProviders);

[JsonSerializable(typeof(TmdbPage))]
[JsonSerializable(typeof(TmdbArtwork))]
[JsonSerializable(typeof(TmdbMovieDetails))]
[JsonSerializable(typeof(TmdbTvDetails))]
[JsonSerializable(typeof(TmdbWatchProviders))]
[JsonSerializable(typeof(TmdbProviderList))]
internal sealed partial class TmdbJsonContext : JsonSerializerContext;
