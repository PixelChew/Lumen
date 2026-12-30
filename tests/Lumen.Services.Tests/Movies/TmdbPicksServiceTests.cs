using System.Net;
using Lumen.Core;
using Lumen.Services.Movies;
using Lumen.Services.Tests.Weather;

namespace Lumen.Services.Tests.Movies;

public class TmdbPicksServiceTests
{
    private sealed class Secrets : ISecretStore
    {
        public readonly Dictionary<string, string> Saved = [];
        public int Reads;
        public string? Read(string name) { Reads++; return Saved.GetValueOrDefault(name); }
        public void Write(string name, string value) => Saved[name] = value;
        public void Delete(string name) => Saved.Remove(name);
    }

    private const string Page = """
        {"page":1,"total_pages":3,"results":[
          {"id":10,"title":"A film","poster_path":"/ap.jpg","backdrop_path":"/a.jpg","release_date":"2026-05-01","genre_ids":[53,12],"vote_average":7.8,"overview":"Plot","adult":false},
          {"id":12,"name":"A show","poster_path":"/bp.jpg","backdrop_path":"/b.jpg","first_air_date":"2024-03-01","genre_ids":[18],"vote_average":8.3,"overview":"Show plot"},
          {"id":13,"title":"No picture","poster_path":null,"backdrop_path":null},
          {"id":14,"title":"Adults only","backdrop_path":"/x.jpg","adult":true}
        ]}
        """;

    private const string MovieDetail = """
        {"id":10,"title":"Nine Fathoms","backdrop_path":"/a.jpg","poster_path":"/ap.jpg","release_date":"2026-05-01","runtime":124,
         "genres":[{"name":"Thriller"},{"name":"Adventure"}],"vote_average":7.8,"overview":"A diver.",
         "credits":{"cast":[{"name":"Theo Marchetti"},{"name":"Akosua Bell"}],"crew":[{"name":"Ines Varga","job":"Director"},{"name":"Ines Varga","job":"Writer"}]},
         "release_dates":{"results":[{"iso_3166_1":"AU","release_dates":[{"certification":"M"}]}]},
         "watch/providers":{"results":{"AU":{"flatrate":[{"provider_name":"Netflix"}],"rent":[{"provider_name":"Apple TV"}]}}}}
        """;

    private static (TmdbPicksService, StubHttpMessageHandler, Secrets, List<string?>) Make(
        HttpStatusCode status = HttpStatusCode.OK, Exception? error = null, string? body = null)
    {
        var sent = new List<string?>();
        var web = new StubHttpMessageHandler((request, _) =>
        {
            sent.Add(request.Headers.Authorization?.ToString());
            return error is null ? Task.FromResult(StubHttpMessageHandler.JsonResponse(body ?? Page, status)) : Task.FromException<HttpResponseMessage>(error);
        });
        var secrets = new Secrets();
        return (new TmdbPicksService(new HttpClient(web), secrets), web, secrets, sent);
    }

    [Fact]
    public async Task WithoutAKeyNothingIsSentAndHasKeyIsCached()
    {
        var (service, web, secrets, _) = Make();
        var initialReads = secrets.Reads;
        Assert.False(service.HasKey);
        Assert.False(service.HasKey);
        Assert.Equal(initialReads, secrets.Reads);
        Assert.Empty((await service.GetPageAsync(new PickQuery(false), 1)).Picks);
        Assert.Null(await service.GetServicesAsync(10, false));
        Assert.Empty(web.Requests);
    }

    [Fact]
    public async Task MoviesAndShowsAreReadWithGenresAndPictures()
    {
        var (service, _, _, _) = Make();
        Assert.Null(await service.UseKeyAsync(" a-long.read_token "));
        var page = await service.GetPageAsync(new PickQuery(false), 1);
        var picks = page.Picks;
        Assert.True(page.HasMore);
        // The kind is the one asked for. TMDB leaves it out of most lists.
        Assert.Equal([("A film", false)], picks.Select(p => (p.Title, p.IsTv)));
        page = await service.GetPageAsync(new PickQuery(true), 3);
        Assert.Equal([("A show", true)], page.Picks.Select(p => (p.Title, p.IsTv)));
        Assert.False(page.HasMore);
        Assert.Equal("https://image.tmdb.org/t/p/w342/ap.jpg", picks[0].Poster!.AbsoluteUri);
        Assert.Equal("https://image.tmdb.org/t/p/w1280/a.jpg", picks[0].Backdrop!.AbsoluteUri);
        Assert.Equal(["Thriller", "Adventure"], picks[0].GenreList);
    }

    [Fact]
    public async Task DetailsReturnCreditsCertificationAndWatchProviders()
    {
        var (service, _, secrets, _) = Make(body: MovieDetail);
        secrets.Saved["tmdb-key"] = "long-token";
        var details = await service.GetDetailsAsync(10, isTv: false, region: "AU");
        Assert.NotNull(details);
        Assert.Equal("Nine Fathoms", details.Title);
        Assert.Equal("2 h 4 min", details.RuntimeOrSeasons);
        Assert.Equal("M", details.Certification);
        Assert.Equal("Ines Varga", details.LeadCredit);
        Assert.Equal(["Netflix", "Apple TV"], details.WatchOn.Select(w => w.Name));
    }

    [Fact]
    public async Task ALongTokenGoesInTheHeaderAndAShortKeyInTheAddress()
    {
        var (service, web, secrets, sent) = Make();
        await service.UseKeyAsync("long-token");
        Assert.Equal("Bearer long-token", sent[^1]);
        Assert.DoesNotContain("long-token", web.Requests[^1].Query);

        var key = new string('a', 32);
        await service.UseKeyAsync(key);
        Assert.Null(sent[^1]);
        Assert.Contains("api_key=" + key, web.Requests[^1].Query);
        Assert.Equal(key, secrets.Saved["tmdb-key"]);
        service.RemoveKey();
        Assert.False(service.HasKey);
    }

    [Fact]
    public async Task CallerCancellationPropagatesFromUseKeyAsync()
    {
        var (service, _, _, _) = Make(error: new TaskCanceledException());
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.UseKeyAsync("token", cts.Token));
    }

    [Fact]
    public async Task ARefusedKeyIsNotKept()
    {
        var (service, _, secrets, _) = Make(HttpStatusCode.Unauthorized);
        Assert.Equal("Invalid TMDB key", await service.UseKeyAsync("nope"));
        Assert.Equal("Invalid TMDB key", await service.UseKeyAsync("two\nlines"));
        Assert.Empty(secrets.Saved);
    }

    [Fact]
    public async Task NoConnectionIsSaidAsSuch()
    {
        var (service, _, secrets, _) = Make(error: new HttpRequestException("down"));
        Assert.Equal("Couldn't reach TMDB", await service.UseKeyAsync("token"));
        Assert.Empty(secrets.Saved);
    }

    private static (TmdbPicksService, StubHttpMessageHandler) Answering(Func<Uri, string?> answer)
    {
        var web = new StubHttpMessageHandler((request, _) => answer(request.RequestUri!) is { } body
            ? Task.FromResult(StubHttpMessageHandler.JsonResponse(body))
            : Task.FromException<HttpResponseMessage>(new HttpRequestException("down")));
        var secrets = new Secrets();
        secrets.Saved["tmdb-key"] = "long-token";
        return (new TmdbPicksService(new HttpClient(web), secrets), web);
    }

    [Fact]
    public async Task WhereATitleStreamsHereIsFoundAndKept()
    {
        var (service, web) = Answering(uri => uri.AbsolutePath.Contains("/movie/10/", StringComparison.Ordinal)
            ? """{"id":10,"results":{"AU":{"flatrate":[{"provider_name":"Netflix Standard with Ads"}],"rent":[{"provider_name":"Apple TV"}]},"US":{"flatrate":[{"provider_name":"Hulu"}]}}}"""
            : uri.AbsolutePath.Contains("/movie/11/", StringComparison.Ordinal) ? """{"results":{"US":{"flatrate":[{"provider_name":"Netflix"}]}}}""" : null);
        Assert.Equal(["Netflix"], (await service.GetServicesAsync(10, false))!);
        Assert.Equal(["Netflix"], (await service.GetServicesAsync(10, false))!);
        Assert.Single(web.Requests);
        Assert.Empty((await service.GetServicesAsync(11, false))!);
        Assert.Null(await service.GetServicesAsync(12, true));
    }

    [Theory]
    [InlineData(false, "Action", "/3/discover/movie", "with_genres=28&")]
    [InlineData(true, "Action", "/3/discover/tv", "with_genres=10759&")]
    [InlineData(true, "Family", "/3/discover/tv", "with_genres=10751%7C10762&")]
    [InlineData(false, "Horror", "/3/discover/movie", "with_genres=27&")]
    [InlineData(true, "Horror", "/3/discover/tv", "with_keywords=315058&")]
    public async Task AGenreUsesTmdbsNumberForThatKind(bool isTv, string genre, string path, string query)
    {
        var (service, web) = Answering(_ => Page);
        Assert.NotEmpty((await service.GetPageAsync(new PickQuery(isTv, Genres: [genre]), 2)).Picks);
        var asked = Assert.Single(web.Requests);
        Assert.Equal(path, asked.AbsolutePath);
        Assert.Contains(query, asked.Query);
        Assert.Contains("page=2", asked.Query);
    }

    [Fact]
    public async Task EveryGenreCanBeAskedForOfBothKinds()
    {
        var (service, web) = Answering(_ => Page);
        foreach (var genre in MovieGenres.All)
        {
            await service.GetPageAsync(new PickQuery(false, Genres: [genre]), 1);
            await service.GetPageAsync(new PickQuery(true, Genres: [genre]), 1);
        }
        Assert.Equal(MovieGenres.All.Count * 2, web.Requests.Count);
        // Two requests, one by genre and one by keyword, make one page without repeats.
        Assert.Single((await service.GetPageAsync(new PickQuery(true, Genres: ["Horror", "Comedy"]), 1)).Picks);
        Assert.Equal(MovieGenres.All.Count * 2 + 2, web.Requests.Count);
    }

    [Fact]
    public async Task MyServicesAreAskedOfTmdbByNumber()
    {
        var (service, web) = Answering(uri => uri.AbsolutePath.Contains("/watch/providers/", StringComparison.Ordinal)
            ? """{"results":[{"provider_id":8,"provider_name":"Netflix"},{"provider_id":1796,"provider_name":"Netflix Standard with Ads"},{"provider_id":21,"provider_name":"Stan"}]}"""
            : Page);
        await service.GetPageAsync(new PickQuery(false, Services: ["Netflix"]), 1);
        await service.GetPageAsync(new PickQuery(false, Services: ["Netflix"]), 2);
        Assert.Contains("watch_region=AU", web.Requests[^1].Query);
        Assert.Contains("with_watch_providers=8%7C1796&", web.Requests[^1].Query);
        Assert.Equal(3, web.Requests.Count);
        var none = await service.GetPageAsync(new PickQuery(false, Services: ["Binge"]), 1);
        Assert.Empty(none.Picks);
        Assert.False(none.HasMore);
    }

    [Fact]
    public async Task ASearchIsNarrowedToMyServicesAndGenres()
    {
        var (service, web) = Answering(uri => uri.AbsolutePath.EndsWith("/watch/providers", StringComparison.Ordinal)
            ? """{"results":{"AU":{"flatrate":[{"provider_name":"Stan"}]}}}""" : Page);
        Assert.Single((await service.GetPageAsync(new PickQuery(false, " a & b ", ["Thriller"], ["Stan"]), 1)).Picks);
        Assert.Contains("query=a%20%26%20b&page=1", web.Requests[0].Query);
        var other = await service.GetPageAsync(new PickQuery(false, "a", Services: ["Netflix"]), 1);
        Assert.Empty(other.Picks);
        Assert.True(other.HasMore);
        Assert.Empty((await service.GetPageAsync(new PickQuery(false, "a", ["Comedy"]), 1)).Picks);
    }

    [Fact]
    public async Task NothingIsAskedPastTmdbsLastPage()
    {
        var (service, web) = Answering(_ => Page.Replace("\"total_pages\":3", "\"total_pages\":900", StringComparison.Ordinal));
        Assert.True((await service.GetPageAsync(new PickQuery(false), 499)).HasMore);
        Assert.False((await service.GetPageAsync(new PickQuery(false), 500)).HasMore);
        Assert.Empty((await service.GetPageAsync(new PickQuery(false), 501)).Picks);
        Assert.Equal(2, web.Requests.Count);
    }

    [Fact]
    public async Task GenrePicturesAreLargeAndOneMissingDoesNotLoseTheRest()
    {
        var (service, _) = Answering(uri => uri.AbsolutePath.EndsWith("/movie/694", StringComparison.Ordinal) ? null : """{"backdrop_path":"/art.jpg"}""");
        var pictures = await service.GetGenrePicturesAsync();
        Assert.Equal(MovieGenres.All.Count - 1, pictures.Count);
        Assert.Equal("https://image.tmdb.org/t/p/w1280/art.jpg", pictures["Action"].AbsoluteUri);
    }

    [Fact]
    public async Task EachServiceGetsItsOwnLogoRatherThanAChannelsLogo()
    {
        var web = new StubHttpMessageHandler((request, _) => Task.FromResult(StubHttpMessageHandler.JsonResponse(
            request.RequestUri!.AbsolutePath.EndsWith("/tv", StringComparison.Ordinal)
                ? """{"results":[{"provider_name":"ABC iview","logo_path":"/abc.jpg"},{"provider_name":"No logo","logo_path":null}]}"""
                : """{"results":[{"provider_name":"Paramount+ Amazon Channel","logo_path":"/channel.jpg"},{"provider_name":"Paramount Plus","logo_path":"/pp.jpg"}]}""", HttpStatusCode.OK)));
        var secrets = new Secrets();
        secrets.Saved["tmdb-key"] = "long-token";
        var logos = await new TmdbPicksService(new HttpClient(web), secrets).GetServiceLogosAsync();
        Assert.Equal(2, logos.Count);
        Assert.Equal("https://image.tmdb.org/t/p/w154/pp.jpg", logos["Paramount+"].AbsoluteUri);
        Assert.Equal("https://image.tmdb.org/t/p/w154/abc.jpg", logos["ABC iview"].AbsoluteUri);
        Assert.All(web.Requests, r => Assert.Contains("watch_region=AU", r.Query));
    }
}
