using System.Net;
using Lumen.Core;
using Lumen.Services.Places;
using Lumen.Services.Tests.Weather;
using Xunit;

namespace Lumen.Services.Tests.Places;

public sealed class PlaceNamesTests
{
    private static async Task<(Place?, StubHttpMessageHandler)> FindAsync(string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        var handler = new StubHttpMessageHandler((_, _) => Task.FromResult(StubHttpMessageHandler.JsonResponse(json, status)));
        using var http = new HttpClient(handler);
        return (await new PlaceNames(http).FindAsync(51.51234, -0.12987), handler);
    }

    [Fact]
    public async Task NamesTheSuburbTheCityAndTheRegion()
    {
        var (place, handler) = await FindAsync("""{"locality":"City of Westminster","city":"London","principalSubdivision":"England"}""");
        Assert.Equal(new Place("City of Westminster", "London, England", 51.51, -0.13), place);
        // Only rounded coordinates are sent.
        Assert.Contains("latitude=51.51&longitude=-0.13&", Assert.Single(handler.Requests).AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATownThatIsItsOwnCityIsSaidOnce() =>
        Assert.Equal("Hobart, Tasmania", (await FindAsync("""{"locality":"Hobart","city":"Hobart","principalSubdivision":"Tasmania"}""")).Item1!.ToString());

    [Theory]
    [InlineData("""{"locality":"","city":""}""", HttpStatusCode.OK)]
    [InlineData("not json", HttpStatusCode.OK)]
    [InlineData("{}", HttpStatusCode.InternalServerError)]
    public async Task NoNameIsNotAnError(string json, HttpStatusCode status) => Assert.Null((await FindAsync(json, status)).Item1);
}
