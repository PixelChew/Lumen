using System.Net;
using Lumen.Core;
using Lumen.Services.Places;
using Lumen.Services.Tests.Weather;
using Xunit;

namespace Lumen.Services.Tests.Places;

public sealed class OpenMeteoPlaceSearchTests
{
    private static StubHttpMessageHandler Answering(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new((_, _) => Task.FromResult(StubHttpMessageHandler.JsonResponse(json, status)));

    private static async Task<IReadOnlyList<Place>> SearchAsync(StubHttpMessageHandler handler, string text)
    {
        using var http = new HttpClient(handler);
        return await new OpenMeteoPlaceSearch(http).SearchAsync(text);
    }

    [Fact]
    public async Task ParsesResultsAndSkipsIncompleteOnes()
    {
        var found = await SearchAsync(Answering("""
            {"results":[
              {"name":"Newcastle","admin1":"New South Wales","country":"Australia","latitude":-32.9,"longitude":151.8},
              {"name":"Nowhere","latitude":1,"longitude":2},
              {"name":"Broken","latitude":1}
            ]}
            """), "Newcastle");

        Assert.Equal(
            [new Place("Newcastle", "New South Wales, Australia", -32.9, 151.8), new Place("Nowhere", "", 1, 2)],
            found);
    }

    [Fact]
    public async Task EscapesTheTypedName()
    {
        var handler = Answering("{}");

        await SearchAsync(handler, "  St & Co #1  ");

        Assert.EndsWith("&name=St%20%26%20Co%20%231", Assert.Single(handler.Requests).AbsoluteUri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("  a  ")]
    public async Task UnderTwoCharactersAsksNothing(string text)
    {
        var handler = Answering("{}");

        Assert.Empty(await SearchAsync(handler, text));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task NoResultsFieldGivesAnEmptyList() =>
        Assert.Empty(await SearchAsync(Answering("""{"generationtime_ms":0.5}"""), "Zzzz"));

    [Fact]
    public async Task AFailedRequestThrows() =>
        await Assert.ThrowsAsync<HttpRequestException>(() => SearchAsync(Answering("{}", HttpStatusCode.InternalServerError), "Zzzz"));
}
