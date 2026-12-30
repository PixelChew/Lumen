using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;

namespace Lumen.Presentation.Screens;

/// <summary>Filter for Movies and TV browse view.</summary>
public enum MediaFilter { All, Movies, Tv }

/// <summary>One streaming provider row shown in the title info Watch on card.</summary>
public sealed record WatchOptionViewModel(string Name, string Subtitle, string Badge, bool IsMine, Uri? Logo = null);

/// <summary>One large genre tile on the fullscreen Genres screen.</summary>
public sealed record GenreCardViewModel(string Name, Uri? Picture, bool IsSelected);

/// <summary>
/// Powers the Movies and TV screen: weekly trending overview, All/Movies/TV filter,
/// My services filter, search bar, fullscreen Genres screen, and per-title profile.
/// Movies and TV shows come from TMDB as two lists, a page at a time, and more is fetched as the list is scrolled.
/// Never blocks app startup and retries failures every 30 minutes.
/// </summary>
public sealed partial class MoviesViewModel(
    IPicksService? service,
    IUiThread ui,
    TimeProvider time,
    CancellationToken stop,
    Action<IReadOnlyList<string>>? saveServices = null) : ObservableObject
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);
    /// <summary>Pages of 20 fetched first, of movies and of TV shows.</summary>
    private const int FirstPages = 3;
    /// <summary>Two rows. With fewer new titles than this another page is fetched, up to the most rounds.</summary>
    private const int EnoughNew = 10;
    private const int MostRounds = 4;

    private PickBrowse _home = new(new PickQuery(false), new PickQuery(true));
    /// <summary>The list for a search, genres or services. Null while this week's titles are on screen.</summary>
    private PickBrowse? _narrowed;
    private PickBrowse Current => _narrowed ?? _home;
    private readonly List<Pick> _shown = [];
    private readonly HashSet<(int Id, bool IsTv)> _shownIds = [];
    private (PickBrowse Browse, MediaFilter Filter, bool IsLoaded)? _shownFrom;
    private DateTimeOffset _nextMore = DateTimeOffset.MinValue;

    private DateTimeOffset _next = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastUpdated;
    private bool _isLoading;
    private bool _hasFailed;
    private bool _isRefused;
    private DateTimeOffset _nextGenrePictures = DateTimeOffset.MinValue;
    private bool _genrePicturesLoaded;
    private bool _loadingGenrePictures;
    private bool _loadingLogos;
    private IReadOnlyDictionary<string, Uri> _logos = new Dictionary<string, Uri>();
    /// <summary>Counts key changes, so an answer for an old key is dropped.</summary>
    private int _key;
    private int _detailsTurn;
    private readonly HashSet<string> _selectedGenres = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, Uri> _genrePictures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every title on the list now, with the large one first.</summary>
    public IReadOnlyList<Pick> Picks => _shown;
    [ObservableProperty] public partial Pick? Hero { get; private set; }
    [ObservableProperty] public partial string HeroLabel { get; private set; } = "";
    /// <summary>Titles are added to the end as more arrive. A different list is a new collection.</summary>
    [ObservableProperty] public partial ObservableCollection<Pick> GridPicks { get; private set; } = [];
    [ObservableProperty] public partial bool IsLoadingMore { get; private set; }
    [ObservableProperty] public partial bool HasLoadMoreFailed { get; private set; }
    /// <summary>TMDB answered, and nothing matches.</summary>
    [ObservableProperty] public partial bool IsEmpty { get; private set; }
    [ObservableProperty] public partial bool IsLoading { get; private set; }
    [ObservableProperty] public partial bool IsAvailable { get; private set; }
    [ObservableProperty] public partial string Status { get; private set; } = "";

    [ObservableProperty] public partial MediaFilter Filter { get; set; } = MediaFilter.All;
    [ObservableProperty] public partial bool OnlyMyServices { get; set; }
    [ObservableProperty] public partial IReadOnlyList<string> MyServices { get; private set; } = [];
    [ObservableProperty] public partial string SearchQuery { get; set; } = "";
    [ObservableProperty] public partial bool IsSearching { get; private set; }
    /// <summary>TMDB did not answer the last search, so only this week's titles were looked through.</summary>
    [ObservableProperty] public partial bool HasSearchFailed { get; private set; }
    [ObservableProperty] public partial bool IsOfflineWithCache { get; private set; }
    [ObservableProperty] public partial string OfflineBannerText { get; private set; } = "";
    [ObservableProperty] public partial bool IsOfflineEmpty { get; private set; }

    // Fullscreen Genres overlay state
    [ObservableProperty] public partial bool IsGenresOpen { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<GenreCardViewModel> GenreCards { get; private set; } = [];
    public bool HasActiveGenre => _selectedGenres.Count > 0;
    public string GenresButtonText => _selectedGenres.Count switch
    {
        0 => "View genres",
        1 => $"Genre: {_selectedGenres.First()}",
        _ => $"Genres ({_selectedGenres.Count})",
    };

    // Title info profile state
    [ObservableProperty] public partial Pick? SelectedPick { get; private set; }
    [ObservableProperty] public partial PickDetails? SelectedDetails { get; private set; }
    [ObservableProperty] public partial IReadOnlyList<WatchOptionViewModel> SelectedWatchOptions { get; private set; } = [];
    [ObservableProperty] public partial bool IsLoadingDetails { get; private set; }
    public bool IsProfileOpen => SelectedPick is not null;
    public bool IsBrowseOpen => !IsProfileOpen && !IsGenresOpen;

    public IReadOnlyList<string> AvailableGenres => MovieGenres.All;
    public IReadOnlyCollection<string> SelectedGenres => _selectedGenres;
    public bool HasKey => service?.HasKey == true;

    partial void OnFilterChanged(MediaFilter value) => Browse();
    partial void OnOnlyMyServicesChanged(bool value) => Browse();
    partial void OnIsGenresOpenChanged(bool value) => OnPropertyChanged(nameof(IsBrowseOpen));
    partial void OnSelectedPickChanged(Pick? value)
    {
        OnPropertyChanged(nameof(IsProfileOpen));
        OnPropertyChanged(nameof(IsBrowseOpen));
    }

    /// <summary>Loads saved streaming services from Settings without triggering a save.</summary>
    internal void LoadServices(IReadOnlyList<string> services)
    {
        MyServices = [.. services.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase)];
        Browse();
    }

    public void SetMyServices(IReadOnlyList<string> services)
    {
        var clean = services.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        MyServices = clean;
        saveServices?.Invoke(clean);
        Browse();
        if (SelectedDetails is not null) UpdateWatchOptions(SelectedDetails);
    }

    /// <summary>TMDB's logo for a service, or a spare one. Null means only the letter can be shown.</summary>
    public Uri? LogoFor(string service) => _logos.GetValueOrDefault(service) ?? StreamingServices.SpareLogo(service);

    private async Task LoadLogosAsync(int key)
    {
        IReadOnlyDictionary<string, Uri>? logos = null;
        try { logos = await service!.GetServiceLogosAsync(stop).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
        catch (Exception e)
        {
            Log.Warning("Movies", $"Could not fetch service logos ({e.GetType().Name})");
        }
        ui.Post(() =>
        {
            if (key != _key) return;
            _loadingLogos = false;
            if (logos is not { Count: > 0 }) return;
            _logos = new Dictionary<string, Uri>(logos, StringComparer.OrdinalIgnoreCase);
            if (SelectedDetails is not null) UpdateWatchOptions(SelectedDetails);
        });
    }

    public bool IsGenreSelected(string genre) => _selectedGenres.Contains(genre);

    public void OpenGenres()
    {
        SelectedPick = null;
        RebuildGenreCards();
        IsGenresOpen = true;
        LoadGenrePictures();
    }

    private void LoadGenrePictures()
    {
        if (_genrePicturesLoaded || _loadingGenrePictures || service is null || !HasKey) return;
        _loadingGenrePictures = true;
        _ = FetchGenrePicturesAsync(_key);
    }

    private async Task FetchGenrePicturesAsync(int key)
    {
        IReadOnlyDictionary<string, Uri>? map = null;
        try { map = await service!.GetGenrePicturesAsync(stop).ConfigureAwait(false); }
        // A request that ran out of time is a failure, not a cancel.
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
        catch (Exception e)
        {
            Log.Warning("Movies", $"Could not fetch genre pictures ({e.GetType().Name})");
        }
        if (map is not null) Log.Info("Movies", $"Got {map.Count} of {MovieGenres.All.Count} genre pictures");

        ui.Post(() =>
        {
            if (key != _key) return;
            _loadingGenrePictures = false;
            // Any that failed are asked for again later, or the next time Genres is opened.
            _nextGenrePictures = time.GetUtcNow() + AppViewModel.RetryEvery;
            if (map is not { Count: > 0 }) return;
            foreach (var (genre, picture) in map) _genrePictures[genre] = picture;
            _genrePicturesLoaded = MovieGenres.All.All(_genrePictures.ContainsKey);
            RebuildGenreCards();
        });
    }

    public void CloseGenres() => IsGenresOpen = false;

    public void ToggleGenre(string genre)
    {
        if (string.IsNullOrWhiteSpace(genre)) return;
        if (!_selectedGenres.Add(genre)) _selectedGenres.Remove(genre);
        Log.Info("Movies", $"Genre {genre} {(_selectedGenres.Contains(genre) ? "on" : "off")}");
        NotifyGenresChanged();
        Browse();
    }

    /// <summary>Toggles a genre from the fullscreen Genres screen and returns to Movies & TV.</summary>
    public void SelectGenreAndClose(string genre)
    {
        ToggleGenre(genre);
        IsGenresOpen = false;
    }

    public void ClearGenres()
    {
        if (_selectedGenres.Count == 0) return;
        _selectedGenres.Clear();
        Log.Info("Movies", "Genre filter cleared");
        NotifyGenresChanged();
        Browse();
    }

    private void NotifyGenresChanged()
    {
        OnPropertyChanged(nameof(SelectedGenres));
        OnPropertyChanged(nameof(HasActiveGenre));
        OnPropertyChanged(nameof(GenresButtonText));
        RebuildGenreCards();
    }

    private void RebuildGenreCards()
    {
        GenreCards = MovieGenres.All.Select(g =>
        {
            _genrePictures.TryGetValue(g, out var pic);
            return new GenreCardViewModel(g, pic, _selectedGenres.Contains(g));
        }).ToList();
    }

    /// <summary>Shows what matches of this week's titles straight away, then everything TMDB finds.</summary>
    public void Search(string query)
    {
        var clean = query?.Trim() ?? "";
        if (clean == SearchQuery)
        {
            if (HasLoadMoreFailed) RetryMore();
            return;
        }
        SearchQuery = clean;
        if (clean.Length > 0) Log.Info("Movies", "Searching");
        Browse();
    }

    /// <summary>Opens the profile for one film or TV show and loads full credits and watch providers.</summary>
    public async Task OpenPickAsync(Pick pick, CancellationToken ct = default)
    {
        IsGenresOpen = false;
        Log.Info("Movies", $"Opened {pick.Title}");
        SelectedPick = pick;
        SelectedDetails = FallbackDetails(pick);
        UpdateWatchOptions(SelectedDetails);
        var turn = ++_detailsTurn;

        if (service is null || !HasKey || pick.Id <= 0)
        {
            IsLoadingDetails = false;
            return;
        }

        IsLoadingDetails = true;
        PickDetails? details = null;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, ct);
            details = await service.GetDetailsAsync(pick.Id, pick.IsTv, "AU", linked.Token).ConfigureAwait(false);
        }
        // A request that ran out of time is a failure, not a cancel.
        catch (OperationCanceledException) when (ct.IsCancellationRequested || stop.IsCancellationRequested) { return; }
        catch (Exception e)
        {
            Log.Warning("Movies", $"Could not fetch title details ({e.GetType().Name})");
        }

        ui.Post(() =>
        {
            if (turn != _detailsTurn || SelectedPick?.Id != pick.Id) return;
            IsLoadingDetails = false;
            if (details is not null)
            {
                SelectedDetails = details;
                UpdateWatchOptions(details);
            }
        });
    }

    public void ClosePick()
    {
        _detailsTurn++;
        IsLoadingDetails = false;
        SelectedPick = null;
        SelectedDetails = null;
        SelectedWatchOptions = [];
    }

    /// <summary>Fetches when it is time to.</summary>
    internal void Tick()
    {
        var has = HasKey;
        if (has && !_isLoading && time.GetUtcNow() >= _next)
        {
            _isLoading = true;
            _ = FetchAsync(_key);
        }
        if (has && !_isLoading && time.GetUtcNow() >= _nextMore && Tab().Any(f => f.HasFailed)) RetryMore();
        if (IsGenresOpen && time.GetUtcNow() >= _nextGenrePictures) LoadGenrePictures();
        Update();
    }

    public void RetryNow()
    {
        if (!HasKey || _isLoading) return;
        RetryMore();
        _next = DateTimeOffset.MinValue;
        Tick();
    }

    public async Task<string?> UseKeyAsync(string key, CancellationToken ct = default)
    {
        if (service is null) return "Movies unavailable";
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, ct);
        var problem = await service.UseKeyAsync(key, linked.Token);
        if (problem is null) ui.Post(Restart);
        return problem;
    }

    public void RemoveKey()
    {
        service?.RemoveKey();
        Restart();
    }

    private void Restart()
    {
        _key++;
        _genrePicturesLoaded = false;
        _nextGenrePictures = DateTimeOffset.MinValue;
        _loadingGenrePictures = _loadingLogos = false;
        _genrePictures.Clear();
        ClosePick();
        (_next, _isLoading, _hasFailed, _isRefused, _lastUpdated) = (DateTimeOffset.MinValue, false, false, false, null);
        SearchQuery = "";
        _narrowed?.Stop();
        _narrowed = null;
        _home = new(new PickQuery(false), new PickQuery(true));
        OnPropertyChanged(nameof(HasKey));
        Browse();
        RebuildGenreCards();
        Tick();
    }

    /// <summary>Fetches this week's titles. The old ones stay on screen until the new ones are here.</summary>
    private async Task FetchAsync(int key)
    {
        var fresh = new PickBrowse(new PickQuery(false), new PickQuery(true));
        var answers = await AskAsync([.. fresh.Feeds.SelectMany(f => f.Plan(FirstPages))], stop).ConfigureAwait(false);
        if (stop.IsCancellationRequested) return;
        ui.Post(() =>
        {
            if (key != _key) return;
            Take(answers);
            _isLoading = false;
            _hasFailed = !fresh.HasAny;
            // Half a list is tried again as soon as none.
            _next = time.GetUtcNow() + (fresh.Feeds.Any(f => f.HasFailed) ? AppViewModel.RetryEvery : Every);
            if (fresh.HasAny)
            {
                Log.Info("Movies", $"Fetched {fresh.Movies.Items.Count} movies and {fresh.Tv.Items.Count} TV shows");
                _lastUpdated = time.GetLocalNow();
                UseHome(fresh);
                if (_logos.Count == 0 && !_loadingLogos)
                {
                    _loadingLogos = true;
                    _ = LoadLogosAsync(key);
                }
            }
            else Log.Warning("Movies", "Trying again in 30 minutes");
            Show();
            Update();
        });
    }

    /// <summary>Keeps what is there when nothing has changed, so a list that was scrolled a long way does not jump.</summary>
    private void UseHome(PickBrowse fresh)
    {
        var movies = Newer(_home.Movies, fresh.Movies);
        var tv = Newer(_home.Tv, fresh.Tv);
        if (movies == _home.Movies && tv == _home.Tv) return;
        _home = new PickBrowse(movies, tv);
    }

    private static PickFeed Newer(PickFeed old, PickFeed fresh)
    {
        // Titles from earlier are better than none.
        if (!fresh.IsLoaded && old.IsLoaded) return old;
        return old.IsLoaded && old.Items.Take(fresh.Items.Count).Select(PickFeed.IdOf).SequenceEqual(fresh.Items.Select(PickFeed.IdOf)) ? old : fresh;
    }

    /// <summary>Goes to the list for the search, genres and services chosen now.</summary>
    private void Browse()
    {
        var genres = MovieGenres.All.Where(_selectedGenres.Contains).ToList();
        IReadOnlyList<string> services = OnlyMyServices ? MyServices : [];
        var wanted = new PickQuery(false, SearchQuery, genres, services);
        if (!Current.IsFor(wanted))
        {
            // This week's titles are kept. Any other list is dropped, with whatever it was still waiting for.
            _narrowed?.Stop();
            _narrowed = wanted.IsTrending ? null : new PickBrowse(wanted, wanted with { IsTv = true });
        }
        Show();
        // Nothing from TMDB yet for this tab.
        if (_narrowed is not null) Load([.. Tab().Where(f => !f.IsLoaded)], 1);
        Update();
    }

    private IEnumerable<PickFeed> Tab() => Filter switch
    {
        MediaFilter.Movies => [Current.Movies],
        MediaFilter.Tv => [Current.Tv],
        _ => Current.Feeds,
    };

    /// <summary>Fetches the next titles for the list on screen. Does nothing while that is already happening, or when there are no more.</summary>
    public void LoadMore()
    {
        // The first titles come from FetchAsync.
        if (_narrowed is null && !_home.HasAny) return;
        Load([.. Tab()], 1);
        Update();
    }

    /// <summary>Tries again after the next titles could not be fetched.</summary>
    public void RetryMore()
    {
        foreach (var feed in Tab()) feed.HasFailed = false;
        LoadMore();
    }

    private void Load(IReadOnlyList<PickFeed> feeds, int round)
    {
        if (service is null || !HasKey) return;
        var ready = feeds.Where(f => f is { IsLoading: false, HasFailed: false, HasMore: true }).ToList();
        if (ready.Count == 0) return;
        foreach (var feed in ready) feed.IsLoading = true;
        _ = LoadAsync(Current, ready, round, _key);
    }

    private async Task LoadAsync(PickBrowse browse, IReadOnlyList<PickFeed> feeds, int round, int key)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, browse.Stopped);
        var ct = linked.Token;
        var answers = await AskAsync([.. feeds.SelectMany(f => f.Plan(1))], ct).ConfigureAwait(false);
        if (ct.IsCancellationRequested) return;
        ui.Post(() =>
        {
            if (key != _key) return;
            Take(answers);
            // A refresh can have swapped one of the two lists, so the lists are compared and not the pair.
            if (Tab().Any(feeds.Contains))
            {
                var before = _shown.Count;
                var added = Show() ? _shown.Count - before : _shown.Count;
                // A page can be all repeats, or titles that are not on your services. A few more are tried, never without end.
                if (added < EnoughNew && round < MostRounds) Load([.. Tab().Where(feeds.Contains)], round + 1);
            }
            Update();
        });
    }

    private sealed record Answer(PickAsk Ask, PickPage? Page, bool IsRefused = false);

    /// <summary>Asks for several pages at once. One that fails does not lose the others.</summary>
    private Task<Answer[]> AskAsync(IReadOnlyList<PickAsk> asks, CancellationToken ct) => Task.WhenAll(asks.Select(async ask =>
    {
        try { return new Answer(ask, await service!.GetPageAsync(ask.Query, ask.Page, ct).ConfigureAwait(false)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return new Answer(ask, null); }
        // The kind of error only. The details can name the request, and the key.
        catch (Exception e)
        {
            Log.Warning("Movies", $"Could not fetch titles ({e.GetType().Name})");
            return new Answer(ask, null, e is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden });
        }
    }));

    private void Take(IReadOnlyList<Answer> answers)
    {
        _isRefused = answers.Any(a => a.IsRefused);
        foreach (var group in answers.GroupBy(a => a.Ask.Feed))
        {
            foreach (var answer in group) group.Key.Take(answer.Ask, answer.Page);
            group.Key.HasFailed = group.All(a => a.Page is null);
            group.Key.IsLoading = false;
            if (group.Key.HasFailed) _nextMore = time.GetUtcNow() + AppViewModel.RetryEvery;
        }
    }

    /// <summary>
    /// Puts the current list on screen. When it is the list already there, new titles only go on the end.
    /// Returns whether it was the same list.
    /// </summary>
    private bool Show()
    {
        // Until TMDB answers, the titles already here that match stand in.
        var isLoaded = _narrowed is null || Tab().Any(f => f.IsLoaded);
        var from = (Current, Filter, isLoaded);
        var isSame = _shown.Count > 0 && from == _shownFrom;
        _shownFrom = from;
        if (isSame)
        {
            Append(Mix(p => !_shownIds.Contains(PickFeed.IdOf(p)), isLoaded));
            return true;
        }

        var list = Mix(_ => true, isLoaded);
        var hasHero = SearchQuery.Length == 0 && list.Count > 0;
        if (_shown.Count > 0 && hasHero == Hero is not null && list.Count >= _shown.Count
            && _shown.Select(PickFeed.IdOf).SequenceEqual(list.Take(_shown.Count).Select(PickFeed.IdOf)))
        {
            HeroLabel = LabelNow();
            Append(list.GetRange(_shown.Count, list.Count - _shown.Count));
            return false;
        }

        _shown.Clear();
        _shownIds.Clear();
        _shown.AddRange(list);
        _shownIds.UnionWith(list.Select(PickFeed.IdOf));
        HeroLabel = LabelNow();
        // Show the large hero card when browsing without a search.
        Hero = hasHero ? list[0] : null;
        GridPicks = new ObservableCollection<Pick>(hasHero ? list.Skip(1) : list);
        OnPropertyChanged(nameof(Picks));
        if (Hero is { Services: null, Id: > 0 } hero && HasKey) _ = FindHeroServicesAsync(hero, _key);
        return false;
    }

    private string LabelNow() => _narrowed is null ? "Number 1 this week" : "Popular";

    private void Append(List<Pick> more)
    {
        if (more.Count == 0) return;
        foreach (var pick in more)
        {
            _shown.Add(pick);
            _shownIds.Add(PickFeed.IdOf(pick));
            GridPicks.Add(pick);
        }
        OnPropertyChanged(nameof(Picks));
    }

    /// <summary>The titles of this tab that pass <paramref name="isWanted"/>. On All, movies and TV shows take turns.</summary>
    private List<Pick> Mix(Func<Pick, bool> isWanted, bool isLoaded)
    {
        var from = isLoaded ? Current : _home;
        bool Wanted(Pick p) => isWanted(p) && (isLoaded || MatchesHere(p));
        List<Pick> movies = Filter == MediaFilter.Tv ? [] : [.. from.Movies.Items.Where(Wanted)];
        List<Pick> tv = Filter == MediaFilter.Movies ? [] : [.. from.Tv.Items.Where(Wanted)];
        if (movies.Count == 0) return tv;
        if (tv.Count == 0) return movies;

        var mixed = new List<Pick>(movies.Count + tv.Count);
        int m = 0, t = 0;
        // The best known title leads. A search goes on that way, so the likeliest answer is not under an obscure namesake.
        var isMovieNext = movies[0].Popularity >= tv[0].Popularity;
        while (m < movies.Count && t < tv.Count)
        {
            if (SearchQuery.Length > 0) isMovieNext = movies[m].Popularity >= tv[t].Popularity;
            mixed.Add(isMovieNext ? movies[m++] : tv[t++]);
            isMovieNext = !isMovieNext;
        }
        mixed.AddRange(movies.Skip(m));
        mixed.AddRange(tv.Skip(t));
        return mixed;
    }

    private bool MatchesHere(Pick pick) =>
        (SearchQuery.Length == 0 || pick.Title.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase))
        && (_selectedGenres.Count == 0 || pick.GenreList.Any(_selectedGenres.Contains))
        && (!OnlyMyServices || MyServices.Count == 0 || pick.ServiceList.Intersect(MyServices, StringComparer.OrdinalIgnoreCase).Any());

    /// <summary>Only the large card says where a title streams, so only that one is looked up.</summary>
    private async Task FindHeroServicesAsync(Pick hero, int key)
    {
        IReadOnlyList<string>? services = null;
        try { services = await service!.GetServicesAsync(hero.Id, hero.IsTv, stop).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
        catch (Exception e)
        {
            Log.Warning("Movies", $"Could not find where the top title streams ({e.GetType().Name})");
        }
        if (services is not { Count: > 0 }) return;
        ui.Post(() =>
        {
            if (key == _key && ReferenceEquals(Hero, hero)) Hero = hero with { Services = services };
        });
    }

    private void Update()
    {
        var has = HasKey;
        var tab = Tab().ToList();
        var isSearch = SearchQuery.Length > 0;
        IsLoading = has && _isLoading && _narrowed is null && !_home.HasAny;
        IsAvailable = has && (_home.HasAny || _isLoading);
        IsLoadingMore = has && tab.Any(f => f.IsLoading);
        IsSearching = isSearch && IsLoadingMore;
        HasSearchFailed = has && isSearch && !IsLoadingMore && tab.All(f => !f.IsLoaded) && tab.Any(f => f.HasFailed);
        IsOfflineWithCache = has && _hasFailed && _home.HasAny;
        OfflineBannerText = _lastUpdated is { } at
            ? $"Showing the list from {at.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant()}"
            : "Showing the saved list";
        IsOfflineEmpty = has && _hasFailed && !_home.HasAny && _shown.Count == 0 && !IsLoadingMore;
        HasLoadMoreFailed = has && !IsOfflineEmpty && !IsLoadingMore && tab.Any(f => f.HasFailed);
        IsEmpty = has && _shown.Count == 0 && !IsLoading && !IsLoadingMore && !IsOfflineEmpty && !HasLoadMoreFailed;
        Status = !has ? "Off" : _isRefused ? "Invalid TMDB key" : _hasFailed ? "Couldn't reach TMDB" : "On";
    }

    private void UpdateWatchOptions(PickDetails details)
    {
        var mine = new HashSet<string>(MyServices, StringComparer.OrdinalIgnoreCase);
        SelectedWatchOptions = details.WatchOn
            .OrderByDescending(w => mine.Contains(w.Name))
            .Select(w =>
            {
                var isMine = mine.Contains(w.Name);
                return new WatchOptionViewModel(w.Name, isMine ? "Yours" : w.Kind, w.Badge, isMine, _logos.GetValueOrDefault(w.Name) ?? w.Logo ?? StreamingServices.SpareLogo(w.Name));
            })
            .ToList();
    }

    private static PickDetails FallbackDetails(Pick pick) => new(
        pick.Id,
        pick.Title,
        pick.IsTv,
        pick.Backdrop ?? pick.Poster,
        pick.Poster ?? pick.Backdrop,
        pick.Year,
        "",
        "",
        pick.GenreList,
        pick.Rating,
        pick.Overview,
        null, null, null, null, null, null, null,
        pick.ServiceList.Select(s => new WatchOption(s, "Subscription")).ToList());
}
