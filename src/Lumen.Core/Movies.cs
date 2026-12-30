namespace Lumen.Core;

/// <summary>A movie or TV show shown in the Movies and TV browser.</summary>
public sealed record Pick(
    int Id,
    string Title,
    bool IsTv,
    Uri? Poster,
    Uri? Backdrop,
    string Year = "",
    IReadOnlyList<string>? Genres = null,
    double Rating = 0,
    string Overview = "",
    IReadOnlyList<string>? Services = null,
    double Popularity = 0)
{
    // Services is null when it is not known where the title streams, and empty when it streams nowhere here.
    public string Kind => IsTv ? "TV show" : "Movie";
    public IReadOnlyList<string> GenreList => Genres ?? [];
    public IReadOnlyList<string> ServiceList => Services ?? [];

    /// <summary>Short summary line shown on the hero card.</summary>
    public string SummaryLine
    {
        get
        {
            var parts = new List<string>(3);
            if (!string.IsNullOrWhiteSpace(Year)) parts.Add(Year);
            parts.Add(Kind);
            if (GenreList.Count > 0) parts.Add(string.Join(", ", GenreList.Take(2)));
            return string.Join(" · ", parts);
        }
    }

    public string ServicesLine => ServiceList.Count > 0 ? "On " + string.Join(", ", ServiceList.Take(2)) : "";
}

/// <summary>One streaming or rental option for a film or TV show.</summary>
public sealed record WatchOption(string Name, string Kind, Uri? Logo = null)
{
    public string Badge => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();
}

/// <summary>Full profile details for a movie or TV show.</summary>
public sealed record PickDetails(
    int Id,
    string Title,
    bool IsTv,
    Uri? Backdrop,
    Uri? Poster,
    string Year,
    string RuntimeOrSeasons,
    string Certification,
    IReadOnlyList<string> Genres,
    double Rating,
    string Overview,
    string? LeadCreditLabel,
    string? LeadCredit,
    string? SecondCreditLabel,
    string? SecondCredit,
    string? Cast,
    string? FourthCreditLabel,
    string? FourthCredit,
    IReadOnlyList<WatchOption> WatchOn)
{
    public string MetaLine
    {
        get
        {
            var parts = new List<string>(5);
            if (!string.IsNullOrWhiteSpace(Year)) parts.Add(Year);
            if (!string.IsNullOrWhiteSpace(RuntimeOrSeasons)) parts.Add(RuntimeOrSeasons);
            if (!string.IsNullOrWhiteSpace(Certification)) parts.Add(Certification);
            if (Genres.Count > 0) parts.Add(string.Join(", ", Genres.Take(3)));
            if (Rating > 0) parts.Add($"★ {Rating:0.0}");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>Streaming services offered in the Your services chooser.</summary>
public static class StreamingServices
{
    public static IReadOnlyList<string> All { get; } =
    [
        "Netflix",
        "Stan",
        "ABC iview",
        "SBS On Demand",
        "Disney+",
        "Prime Video",
        "Binge",
        "HBO Max",
        "Apple TV",
        "Paramount+",
    ];

    // JustWatch, where TMDB gets its streaming data, for when TMDB has no logo or does not answer.
    private static readonly Dictionary<string, Uri> Logos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Netflix"] = JustWatch("207360008/s100/netflix"),
        ["Stan"] = JustWatch("515663/s100/stan"),
        ["ABC iview"] = JustWatch("4953531/s100/iview"),
        ["SBS On Demand"] = JustWatch("305089167/s100/sbsondemand"),
        ["Disney+"] = JustWatch("313118777/s100/disneyplus"),
        ["Prime Video"] = JustWatch("322992749/s100/amazonprimevideo"),
        ["Binge"] = JustWatch("183470172/s100/binge"),
        ["HBO Max"] = JustWatch("332884837/s100/max"),
        ["Apple TV"] = JustWatch("357333613/s100/appletvplus"),
        ["Paramount+"] = JustWatch("242706661/s100/paramountplus"),
    };

    /// <summary>A logo to use when TMDB's cannot be had. Null for services not in the chooser.</summary>
    public static Uri? SpareLogo(string name) => Logos.GetValueOrDefault(name);

    private static Uri JustWatch(string icon) => new($"https://images.justwatch.com/icon/{icon}.jpeg");
}

/// <summary>Genre filters shown as toggles on the Movies and TV screen.</summary>
public static class MovieGenres
{
    public static IReadOnlyList<string> All { get; } =
    [
        "Action",
        "Adventure",
        "Animation",
        "Comedy",
        "Crime",
        "Documentary",
        "Drama",
        "Family",
        "Horror",
        "Romance",
        "Sci-Fi",
        "Thriller",
    ];
}

/// <summary>
/// One list of movies or TV shows. A search comes first, then genres and services. With none of those it is
/// what is trending this week, or what is popular overall when <paramref name="IsPopular"/> is set.
/// </summary>
public sealed record PickQuery(
    bool IsTv,
    string Search = "",
    IReadOnlyList<string>? Genres = null,
    IReadOnlyList<string>? Services = null,
    bool IsPopular = false)
{
    public IReadOnlyList<string> GenreList => Genres ?? [];
    public IReadOnlyList<string> ServiceList => Services ?? [];
    public bool IsTrending => !IsPopular && Search.Length == 0 && GenreList.Count == 0 && ServiceList.Count == 0;
}

/// <summary>One page of a list, and whether there is another after it.</summary>
public sealed record PickPage(IReadOnlyList<Pick> Picks, bool HasMore)
{
    public static PickPage Empty { get; } = new([], false);
}

public interface IPicksService
{
    /// <summary>Without a key there is nothing to ask.</summary>
    bool HasKey { get; }

    /// <summary>One page of a list, best first. Pages count from 1. Empty without a key. Throws when it cannot be fetched.</summary>
    Task<PickPage> GetPageAsync(PickQuery query, int page, CancellationToken ct = default);

    /// <summary>Where one title streams in Australia. Empty when it streams nowhere here, and null when that cannot be found out.</summary>
    Task<IReadOnlyList<string>?> GetServicesAsync(int id, bool isTv, CancellationToken ct = default);

    /// <summary>Fetches full details, credits, and watch providers for one movie or TV show.</summary>
    Task<PickDetails?> GetDetailsAsync(int id, bool isTv, string region = "AU", CancellationToken ct = default);

    /// <summary>Fetches the artwork of a well known title for each genre on the Genres screen. A genre whose picture cannot be had is left out.</summary>
    Task<IReadOnlyDictionary<string, Uri>> GetGenrePicturesAsync(CancellationToken ct = default);

    /// <summary>Fetches the logo of each streaming service offered in Australia, by the name Lumen uses. Throws when none can be fetched.</summary>
    Task<IReadOnlyDictionary<string, Uri>> GetServiceLogosAsync(CancellationToken ct = default);

    /// <summary>Tries a TMDB key and keeps it if it works. Returns what went wrong, or null.</summary>
    Task<string?> UseKeyAsync(string key, CancellationToken ct = default);

    /// <summary>Forgets the key.</summary>
    void RemoveKey();
}
