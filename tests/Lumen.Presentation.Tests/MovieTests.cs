using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class MovieTests
{
    [Fact]
    public async Task WithoutAKeyNothingIsAsked()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        t.App.Tick();
        Assert.False(t.App.Movies.IsAvailable);
        Assert.Equal(0, t.Picks.Asked);
        Assert.Equal("Off", t.App.Movies.Status);
    }

    [Fact]
    public async Task AKeyBringsHeroAndGridPicksOntoMoviesScreen()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        Assert.Contains(t.App.Screens, s => s is MoviesScreenViewModel);
        Assert.Null(await t.App.Movies.UseKeyAsync("key"));
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Count > 0);
        Assert.Equal(8, t.App.Movies.Picks.Count);
        Assert.NotNull(t.App.Movies.Hero);
        Assert.Equal(7, t.App.Movies.GridPicks.Count);

        t.App.Movies.RemoveKey();
        Assert.Empty(t.App.Movies.Picks);
        Assert.Null(t.App.Movies.Hero);
    }

    [Fact]
    public async Task KindGenreAndMyServicesFiltersWorkTogether()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Count == 8);

        t.App.Movies.Filter = MediaFilter.Tv;
        Assert.All(t.App.Movies.Picks, p => Assert.True(p.IsTv));
        Assert.Equal(4, t.App.Movies.Picks.Count);

        t.App.Movies.Filter = MediaFilter.All;
        t.App.Movies.ToggleGenre("Thriller");
        await t.Ui.UntilAsync(() => !t.App.Movies.IsLoadingMore);
        Assert.All(t.App.Movies.Picks, p => Assert.Contains("Thriller", p.GenreList));
        Assert.Equal(4, t.App.Movies.Picks.Count);

        t.App.Movies.ClearGenres();
        t.App.Movies.SetMyServices(["Netflix"]);
        t.App.Movies.OnlyMyServices = true;
        await t.Ui.UntilAsync(() => !t.App.Movies.IsLoadingMore);
        Assert.All(t.App.Movies.Picks, p => Assert.Contains("Netflix", p.ServiceList));
        Assert.Equal(["Netflix"], t.Settings.Saved.StreamingServices);
    }

    [Fact]
    public async Task SearchQueriesTmdbAndClearingRestoresTrending()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Count == 8);

        t.App.Movies.Search("Orbit");
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Any(p => p.Title == "Found: Orbit"));
        Assert.Null(t.App.Movies.Hero);
        Assert.Single(t.App.Movies.GridPicks);

        t.App.Movies.Search("");
        Assert.Equal(8, t.App.Movies.Picks.Count);
        Assert.NotNull(t.App.Movies.Hero);
    }

    // A screen made again reads these back, so the search can still be cleared.
    [Fact]
    public async Task TheSearchAndKindAreStillThereAfterLeavingThePage()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Count == 8);
        t.App.Movies.Filter = MediaFilter.Movies;
        t.App.Movies.Search("Orbit");
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Any(p => p.Title == "Found: Orbit"));

        t.App.OpenPage(AppPage.Weather);
        t.App.OpenPage(AppPage.Movies);
        Assert.Equal("Orbit", t.App.Movies.SearchQuery);
        Assert.Equal(MediaFilter.Movies, t.App.Movies.Filter);

        t.App.Movies.Search("");
        await t.Ui.UntilAsync(() => t.App.Movies.Hero is not null);
        Assert.Equal(4, t.App.Movies.Picks.Count);
    }

    [Fact]
    public async Task OpeningATitleLoadsItsProfileAndMarksUserServices()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        t.App.Movies.SetMyServices(["Netflix"]);
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.Hero is not null);

        await t.App.Movies.OpenPickAsync(t.App.Movies.Hero!);
        await t.Ui.UntilAsync(() => t.App.Movies.SelectedDetails?.LeadCredit == "Ines Varga");
        Assert.True(t.App.Movies.IsProfileOpen);
        Assert.Equal("Yours", t.App.Movies.SelectedWatchOptions[0].Subtitle);
        Assert.True(t.App.Movies.SelectedWatchOptions[0].IsMine);

        t.App.Movies.ClosePick();
        Assert.False(t.App.Movies.IsProfileOpen);
    }

    [Fact]
    public async Task AFailureSetsOfflineStateAndRetriesAfterThirtyMinutes()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        t.Picks.Fails = true;
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.IsOfflineEmpty);
        Assert.Equal(AppState.Ready, t.App.State);

        t.App.Tick();
        Assert.Equal(1, t.Picks.Asked);
        t.Picks.Fails = false;
        t.Time.Now += AppViewModel.RetryEvery;
        t.App.Tick();
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Count == 8);
        Assert.False(t.App.Movies.IsOfflineEmpty);
    }

    [Fact]
    public async Task FullscreenGenresScreenLoadsCardsAndFiltersSelection()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Count == 8);

        Assert.False(t.App.Movies.IsGenresOpen);
        Assert.True(t.App.Movies.IsBrowseOpen);
        Assert.Equal("View genres", t.App.Movies.GenresButtonText);
        Assert.False(t.App.Movies.HasActiveGenre);

        t.App.Movies.OpenGenres();
        Assert.True(t.App.Movies.IsGenresOpen);
        Assert.False(t.App.Movies.IsBrowseOpen);
        await t.Ui.UntilAsync(() => t.App.Movies.GenreCards.Count > 0);
        Assert.Contains(t.App.Movies.GenreCards, g => g.Name == "Thriller");

        t.App.Movies.SelectGenreAndClose("Thriller");
        Assert.False(t.App.Movies.IsGenresOpen);
        Assert.True(t.App.Movies.IsBrowseOpen);
        Assert.True(t.App.Movies.HasActiveGenre);
        Assert.Equal("Genre: Thriller", t.App.Movies.GenresButtonText);
        Assert.All(t.App.Movies.Picks, p => Assert.Contains("Thriller", p.GenreList));

        t.App.Movies.ClearGenres();
        Assert.False(t.App.Movies.HasActiveGenre);
        Assert.Equal("View genres", t.App.Movies.GenresButtonText);
        Assert.Equal(8, t.App.Movies.Picks.Count);
    }

    [Fact]
    public async Task AddingOrRemovingAKeyIsToldToTheScreen()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        var told = 0;
        t.App.Movies.PropertyChanged += (_, e) => told += e.PropertyName == nameof(MoviesViewModel.HasKey) ? 1 : 0;
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.Picks.Count == 8);
        Assert.Equal(1, told);
        t.App.Movies.RemoveKey();
        Assert.Equal(2, told);
    }

    [Fact]
    public async Task AFailedSearchSaysSoAndDropsTheLastResults()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        var movies = t.App.Movies;
        await movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => movies.Picks.Count == 8);
        movies.Search("dune");
        await t.Ui.UntilAsync(() => movies.Picks.Count == 1);
        t.Picks.Fails = true;
        movies.Search("Title 3");
        await t.Ui.UntilAsync(() => movies.HasSearchFailed);
        Assert.Equal(["Title 3"], movies.Picks.Select(p => p.Title));
        Assert.False(movies.IsSearching);
        movies.Search("");
        Assert.False(movies.HasSearchFailed);
    }

    [Fact]
    public async Task ServicesShowTmdbsLogoOrASpareOne()
    {
        await using var t = await TestApp.WithLightsAsync(4);
        t.Picks.Logos["Netflix"] = new Uri("https://example.test/netflix.jpg");
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.LogoFor("Netflix")?.Host == "example.test");
        Assert.All(StreamingServices.All, name => Assert.NotNull(t.App.Movies.LogoFor(name)));
        Assert.Null(t.App.Movies.LogoFor("Some other service"));

        await t.App.Movies.OpenPickAsync(t.App.Movies.Hero!);
        await t.Ui.UntilAsync(() => t.App.Movies.SelectedWatchOptions.Count == 2);
        Assert.Equal(["example.test", "images.justwatch.com"], t.App.Movies.SelectedWatchOptions.Select(w => w.Logo?.Host));
    }

    private static async Task<(TestApp, MoviesViewModel)> OpenAsync(Action<FakePicks>? set = null)
    {
        var t = await TestApp.WithLightsAsync(2);
        set?.Invoke(t.Picks);
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => !t.App.Movies.IsLoading && t.App.Movies.Picks.Count > 0);
        return (t, t.App.Movies);
    }

    private static void HasNoRepeats(MoviesViewModel movies) =>
        Assert.Equal(movies.Picks.Count, movies.Picks.DistinctBy(p => (p.Id, p.IsTv)).Count());

    [Fact]
    public async Task MoviesAndShowsAreFetchedAsTwoListsAndTakeTurns()
    {
        var (t, movies) = await OpenAsync(p => (p.Count, p.Pages) = (40, 9));
        await using var _ = t;
        Assert.Equal(120, movies.Picks.Count);
        Assert.All(movies.Picks.Select((p, i) => (p, i)), x => Assert.Equal(x.i % 2 == 1, x.p.IsTv));
        Assert.Equal("Number 1 this week", movies.HeroLabel);
        movies.Filter = MediaFilter.Tv;
        Assert.Equal(60, movies.Picks.Count);
    }

    [Fact]
    public async Task ScrollingAddsToTheSameListWithoutAskingTwice()
    {
        var (t, movies) = await OpenAsync(p => (p.Count, p.Pages) = (40, 5));
        await using var _ = t;
        var grid = movies.GridPicks;
        var first = movies.Picks.ToList();
        movies.LoadMore();
        movies.LoadMore();
        Assert.True(movies.IsLoadingMore);
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.Same(grid, movies.GridPicks);
        Assert.Equal(160, movies.Picks.Count);
        Assert.Equal(first, movies.Picks.Take(first.Count));
        Assert.Equal(movies.Picks.Skip(1), movies.GridPicks);
        Assert.Equal(1, t.Picks.Requests.Count(r => r.Page == 4 && r.Query.IsTv));

        // One tab only fetches its own kind.
        movies.Filter = MediaFilter.Tv;
        movies.LoadMore();
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.DoesNotContain(t.Picks.Requests, r => r.Page == 5 && !r.Query.IsTv);
        Assert.Equal(100, movies.Picks.Count);
        HasNoRepeats(movies);
    }

    [Fact]
    public async Task AfterEverythingTrendingComesEverythingPopularAndThenItStops()
    {
        var (t, movies) = await OpenAsync();
        await using var _ = t;
        movies.LoadMore();
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.Contains(t.Picks.Requests, r => r.Query.IsPopular && r.Page == 1);
        var asked = t.Picks.Requests.Count;
        movies.LoadMore();
        Assert.False(movies.IsLoadingMore);
        Assert.Equal(asked, t.Picks.Requests.Count);
        Assert.False(movies.HasLoadMoreFailed);
    }

    [Fact]
    public async Task APageThatFailsKeepsTheOthersAndCanBeTriedAgain()
    {
        var isDown = true;
        var (t, movies) = await OpenAsync(p =>
        {
            (p.Count, p.Pages) = (40, 9);
            p.Breaks = (q, page) => isDown && (page == 2 || (q.IsTv && page > 3)) ? new TaskCanceledException() : null;
        });
        await using var _ = t;
        Assert.Equal(80, movies.Picks.Count);
        Assert.False(movies.HasLoadMoreFailed);

        movies.LoadMore();
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.True(movies.HasLoadMoreFailed);
        var asked = t.Picks.Requests.Count;
        movies.LoadMore();
        Assert.Equal(asked, t.Picks.Requests.Count);

        isDown = false;
        movies.RetryMore();
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.False(movies.HasLoadMoreFailed);
        Assert.Equal(120, movies.Picks.Count);
        HasNoRepeats(movies);
    }

    [Fact]
    public async Task OneKindFailingStillShowsTheOther()
    {
        var (t, movies) = await OpenAsync(p => p.Breaks = (q, _) => q.IsTv ? new HttpRequestException("down") : null);
        await using var _ = t;
        Assert.Equal(4, movies.Picks.Count);
        Assert.False(movies.IsOfflineEmpty);
        Assert.True(movies.HasLoadMoreFailed);
        t.Picks.Breaks = null;
        t.Time.Now += AppViewModel.RetryEvery;
        t.App.Tick();
        await t.Ui.UntilAsync(() => movies.Picks.Count == 8);
        Assert.False(movies.HasLoadMoreFailed);
    }

    [Fact]
    public async Task ARefusedKeyIsSaidInSettings()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        t.Picks.Breaks = (_, _) => new HttpRequestException("no", null, System.Net.HttpStatusCode.Unauthorized);
        await t.App.Movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => t.App.Movies.IsOfflineEmpty);
        Assert.Equal("Invalid TMDB key", t.App.Movies.Status);
    }

    [Fact]
    public async Task GenresAndServicesAreAskedOfTmdb()
    {
        var (t, movies) = await OpenAsync(p => (p.Count, p.Pages) = (40, 9));
        await using var _ = t;
        movies.ToggleGenre("Drama");
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.Equal("Popular", movies.HeroLabel);
        movies.LoadMore();
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.Contains(t.Picks.Requests, r => r.Page == 2 && r.Query.GenreList.SequenceEqual(["Drama"]));

        movies.SetMyServices(["Stan"]);
        movies.OnlyMyServices = true;
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        Assert.Contains(t.Picks.Requests, r => r.Query.ServiceList.SequenceEqual(["Stan"]) && r.Query.GenreList.SequenceEqual(["Drama"]));
        HasNoRepeats(movies);
    }

    [Fact]
    public async Task ALateAnswerForTheLastSearchIsDropped()
    {
        var (t, movies) = await OpenAsync();
        await using var _ = t;
        var hold = new TaskCompletionSource();
        t.Picks.Holds = q => q.Search == "first" ? hold.Task : null;
        movies.Search("first");
        Assert.True(movies.IsSearching);
        movies.Search("second");
        hold.SetResult();
        await t.Ui.UntilAsync(() => !movies.IsSearching);
        await Task.Delay(20);
        t.Ui.Run();
        Assert.Equal(["Found: second"], movies.Picks.Select(p => p.Title));
    }

    [Fact]
    public async Task ListsWithNothingNewStopAfterAFewPages()
    {
        var (t, movies) = await OpenAsync(p => (p.Count, p.Pages) = (40, 1000));
        await using var _ = t;
        movies.ToggleGenre("Horror");
        await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        for (var i = 0; i < 5; i++)
        {
            movies.LoadMore();
            await t.Ui.UntilAsync(() => !movies.IsLoadingMore);
        }
        Assert.Equal(10, t.Picks.Requests.Count(r => r.Query.GenreList.Count > 0));
        Assert.True(movies.IsEmpty);
    }

    [Fact]
    public async Task GenrePicturesComeOnceAKeyIsAddedWhileGenresIsOpen()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        var movies = t.App.Movies;
        movies.OpenGenres();
        Assert.All(movies.GenreCards, c => Assert.Null(c.Picture));
        Assert.Equal(0, t.Picks.PicturesAsked);
        await movies.UseKeyAsync("key");
        await t.Ui.UntilAsync(() => movies.GenreCards.Any(c => c.Picture is not null));
        Assert.True(movies.IsGenresOpen);
    }

    [Fact]
    public async Task GenrePicturesThatTimeOutAreAskedForAgain()
    {
        var (t, movies) = await OpenAsync(p => p.PicturesError = new TaskCanceledException());
        await using var _ = t;
        movies.OpenGenres();
        t.Ui.Run();
        Assert.Equal(1, t.Picks.PicturesAsked);
        t.App.Tick();
        Assert.Equal(1, t.Picks.PicturesAsked);
        t.Picks.PicturesError = null;
        movies.CloseGenres();
        movies.OpenGenres();
        await t.Ui.UntilAsync(() => movies.GenreCards.Any(c => c.Picture is not null));
    }
}
