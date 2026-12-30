using Lumen.Core;

namespace Lumen.Presentation.Screens;

/// <summary>One page to ask TMDB for.</summary>
internal sealed record PickAsk(PickFeed Feed, PickQuery Query, int Page);

/// <summary>One list of movies or of TV shows, as far as it has been fetched. Only used on the screen's thread.</summary>
internal sealed class PickFeed(PickQuery query)
{
    /// <summary>Pages in a row with nothing new before the list is taken to have ended.</summary>
    private const int MostDry = 5;

    private readonly HashSet<(int, bool)> _ids = [];
    private readonly Queue<(PickQuery Query, int Page)> _missed = new();
    private PickQuery _query = query;
    private int _next = 1;
    private int _dry;
    private bool _hasEnded;

    public List<Pick> Items { get; } = [];
    public bool IsLoading { get; set; }
    public bool HasFailed { get; set; }
    /// <summary>At least one page has come, even an empty one.</summary>
    public bool IsLoaded { get; private set; }
    public bool HasMore => _missed.Count > 0 || !_hasEnded;

    public static (int Id, bool IsTv) IdOf(Pick pick) => (pick.Id, pick.IsTv);

    /// <summary>The next pages to ask for. Those that failed before come first.</summary>
    public List<PickAsk> Plan(int pages)
    {
        var plan = new List<PickAsk>(pages);
        while (plan.Count < pages && _missed.TryDequeue(out var missed)) plan.Add(new(this, missed.Query, missed.Page));
        while (plan.Count < pages && !_hasEnded) plan.Add(new(this, _query, _next++));
        return plan;
    }

    /// <summary>Adds a page. Null is a page that failed, which is asked for again.</summary>
    public void Take(PickAsk ask, PickPage? page)
    {
        if (page is null)
        {
            _missed.Enqueue((ask.Query, ask.Page));
            return;
        }
        IsLoaded = true;
        var before = Items.Count;
        // TMDB's lists move while they are read, so a title can come twice.
        Items.AddRange(page.Picks.Where(p => _ids.Add(IdOf(p))));
        _dry = Items.Count > before ? 0 : _dry + 1;
        if (_dry >= MostDry) _hasEnded = true;
        // An answer from before the list moved on to popular titles says nothing about those.
        else if (!page.HasMore && ask.Query == _query)
        {
            // After everything trending comes everything popular.
            if (_query.IsTrending) (_query, _next) = (_query with { IsPopular = true }, 1);
            else _hasEnded = true;
        }
    }
}

/// <summary>The movies and the TV shows for one search, or one choice of genres and services.</summary>
internal sealed class PickBrowse(PickFeed movies, PickFeed tv)
{
    private readonly CancellationTokenSource _stop = new();
    private readonly PickQuery? _query;

    public PickBrowse(PickQuery movies, PickQuery tv) : this(new PickFeed(movies), new PickFeed(tv)) => _query = movies;

    public PickFeed Movies { get; } = movies;
    public PickFeed Tv { get; } = tv;
    public IReadOnlyList<PickFeed> Feeds { get; } = [movies, tv];
    public bool HasAny => Movies.IsLoaded || Tv.IsLoaded;

    /// <summary>Ends when nobody wants this list any more.</summary>
    public CancellationToken Stopped => _stop.Token;
    public void Stop() => _stop.Cancel();

    /// <summary>Whether this is the list for the same search, genres and services.</summary>
    public bool IsFor(PickQuery query) => _query is null || _query.IsTrending
        ? query.IsTrending
        : _query.Search == query.Search && _query.GenreList.SequenceEqual(query.GenreList) && _query.ServiceList.SequenceEqual(query.ServiceList);
}
