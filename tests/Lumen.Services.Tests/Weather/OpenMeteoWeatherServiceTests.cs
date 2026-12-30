using System.Net;
using System.Text.Json.Nodes;
using Lumen.Core;
using Lumen.Services.Weather;
using Xunit;

namespace Lumen.Services.Tests.Weather;

public sealed class OpenMeteoWeatherServiceTests
{
    private static readonly DateTimeOffset BaseUtcNow = new(2026, 12, 28, 8, 30, 0, TimeSpan.Zero);

    private static string LoadFixture(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Weather", "Fixtures", name));

    [Theory]
    [InlineData(0, Sky.Clear)]
    [InlineData(1, Sky.PartlyCloudy)]
    [InlineData(2, Sky.PartlyCloudy)]
    [InlineData(3, Sky.Cloudy)]
    [InlineData(45, Sky.Fog)]
    [InlineData(48, Sky.Fog)]
    [InlineData(51, Sky.Rain)]
    [InlineData(53, Sky.Rain)]
    [InlineData(55, Sky.Rain)]
    [InlineData(56, Sky.Rain)]
    [InlineData(57, Sky.Rain)]
    [InlineData(61, Sky.Rain)]
    [InlineData(63, Sky.Rain)]
    [InlineData(65, Sky.Rain)]
    [InlineData(66, Sky.Rain)]
    [InlineData(67, Sky.Rain)]
    [InlineData(71, Sky.Snow)]
    [InlineData(73, Sky.Snow)]
    [InlineData(75, Sky.Snow)]
    [InlineData(77, Sky.Snow)]
    [InlineData(80, Sky.Rain)]
    [InlineData(81, Sky.Rain)]
    [InlineData(82, Sky.Rain)]
    [InlineData(85, Sky.Snow)]
    [InlineData(86, Sky.Snow)]
    [InlineData(95, Sky.Storm)]
    [InlineData(96, Sky.Storm)]
    [InlineData(99, Sky.Storm)]
    [InlineData(999, Sky.Cloudy)]
    public void MapsWmoWeatherCodesToSky(int code, Sky expected)
    {
        Assert.Equal(expected, WeatherCodeMapper.ToSky(code));
    }

    [Fact]
    public async Task ParsesActualTemperatureUnitsAndForecastWindowInSydneyTimeZone()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(LoadFixture("sydney-summer.json"))));
        using var http = new HttpClient(handler);
        var clock = new FakeTimeProvider(BaseUtcNow);
        var service = new OpenMeteoWeatherService(http, clock);

        var weather = await service.GetAsync(-33.8688, 151.2093);

        // Actual temperature (23.4), not apparent_temperature (27.9)
        Assert.Equal(23.4, weather.Temperature);
        Assert.Equal(Sky.PartlyCloudy, weather.Sky);
        Assert.False(weather.IsNight);
        Assert.Equal(27.1, weather.High);
        Assert.Equal(17.2, weather.Low);
        Assert.Equal(35, weather.RainChance);
        Assert.Equal(16.2, weather.Wind);
        Assert.Equal(TimeSpan.FromHours(11), weather.Updated.Offset);
        Assert.Equal(BaseUtcNow, weather.Updated.ToUniversalTime());

        // Seven hours ahead, crossing midnight into 2026-12-29
        Assert.Equal(7, weather.Hours.Count);
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 20, 0, 0, TimeSpan.FromHours(11)), weather.Hours[0].Time);
        Assert.False(weather.Hours[0].IsNight); // 20:00 < sunset 20:09
        Assert.Equal(new DateTimeOffset(2026, 12, 28, 21, 0, 0, TimeSpan.FromHours(11)), weather.Hours[1].Time);
        Assert.True(weather.Hours[1].IsNight); // 21:00 >= sunset 20:09
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 2, 0, 0, TimeSpan.FromHours(11)), weather.Hours[6].Time);
        Assert.Equal(Sky.Rain, weather.Hours[6].Sky);
        Assert.True(weather.Hours[6].IsNight);

        // Five days ahead (after today 2026-12-28)
        Assert.Equal(5, weather.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 29), weather.Days[0].Date);
        Assert.Equal(Sky.Rain, weather.Days[0].Sky);
        Assert.Equal(new DateOnly(2027, 1, 2), weather.Days[4].Date);
        Assert.Equal(Sky.Storm, weather.Days[4].Sky);
    }

    [Fact]
    public async Task ComputesNightFromSunriseAndSunsetEvenIfIsDayDisagrees()
    {
        var json = JsonNode.Parse(LoadFixture("sydney-summer.json"))!.AsObject();
        var current = json["current"]!.AsObject();
        current["time"] = "2026-12-28T20:09"; // exact sunset
        current["is_day"] = 1; // intentionally contradicts sunset

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(json.ToJsonString())));
        using var http = new HttpClient(handler);
        var service = new OpenMeteoWeatherService(http, new FakeTimeProvider(BaseUtcNow));

        var weather = await service.GetAsync(-33.87, 151.21);
        Assert.True(weather.IsNight);

        current["time"] = "2026-12-28T05:43"; // exact sunrise
        current["is_day"] = 0; // intentionally contradicts sunrise
        var handler2 = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(json.ToJsonString())));
        using var http2 = new HttpClient(handler2);
        var service2 = new OpenMeteoWeatherService(http2, new FakeTimeProvider(BaseUtcNow));

        var sunriseWeather = await service2.GetAsync(-33.87, 151.21);
        Assert.False(sunriseWeather.IsNight);

        current["time"] = "2026-12-28T05:42"; // one minute before sunrise
        current["is_day"] = 1;
        var handler3 = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(json.ToJsonString())));
        using var http3 = new HttpClient(handler3);
        var service3 = new OpenMeteoWeatherService(http3, new FakeTimeProvider(BaseUtcNow));

        var preSunriseWeather = await service3.GetAsync(-33.87, 151.21);
        Assert.True(preSunriseWeather.IsNight);
    }

    [Fact]
    public async Task ParsesTokyoTimeZoneWithoutDst()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(LoadFixture("tokyo-day.json"))));
        using var http = new HttpClient(handler);
        var service = new OpenMeteoWeatherService(http, new FakeTimeProvider(BaseUtcNow));

        var weather = await service.GetAsync(35.6895, 139.6917);

        Assert.Equal(TimeSpan.FromHours(9), weather.Updated.Offset);
        Assert.False(weather.IsNight);
        Assert.Equal(7, weather.Hours.Count);
        Assert.All(weather.Hours, h => Assert.Equal(TimeSpan.FromHours(9), h.Time.Offset));
        Assert.False(weather.Hours[0].IsNight); // 15:00 < 16:36
        Assert.False(weather.Hours[1].IsNight); // 16:00 < 16:36
        Assert.True(weather.Hours[2].IsNight); // 17:00 >= 16:36
        Assert.Equal(5, weather.Days.Count);
        Assert.Equal(Sky.Fog, weather.Days[1].Sky);
        Assert.Equal(Sky.Snow, weather.Days[2].Sky);
    }

    [Fact]
    public async Task RoundsCoordinatesAndRequestsActualCelsiusKmhAutoTimezone()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(LoadFixture("sydney-summer.json"))));
        using var http = new HttpClient(handler);
        var service = new OpenMeteoWeatherService(http, new FakeTimeProvider(BaseUtcNow));

        await service.GetAsync(-33.8688, 151.2093);

        var uri = Assert.Single(handler.Requests);
        var query = uri.Query;
        Assert.Contains("latitude=-33.87", query);
        Assert.Contains("longitude=151.21", query);
        Assert.Contains("temperature_2m", query);
        Assert.DoesNotContain("apparent_temperature", query);
        Assert.Contains("temperature_unit=celsius", query);
        Assert.Contains("wind_speed_unit=kmh", query);
        Assert.Contains("timezone=auto", query);

        // Different raw coordinates rounding to the same 2 decimals hit the cache
        await service.GetAsync(-33.8712, 151.2141);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(12.125, 12.13)]
    [InlineData(-12.125, -12.13)]
    [InlineData(-0.001, 0.0)]
    [InlineData(0.004, 0.0)]
    public void RoundCoordinateRoundsAwayFromZeroAndNormalisesNegativeZero(double input, double expected)
    {
        var actual = OpenMeteoWeatherService.RoundCoordinate(input);
        Assert.Equal(expected, actual);
        Assert.False(double.IsNegative(actual) && actual == 0.0);
    }

    [Fact]
    public async Task CachesForFifteenMinutesAndReturnsStaleAnswerWhenOffline()
    {
        var online = true;
        var payload = LoadFixture("sydney-summer.json");
        var handler = new StubHttpMessageHandler((_, _) =>
            online
                ? Task.FromResult(StubHttpMessageHandler.JsonResponse(payload))
                : throw new HttpRequestException("Network unreachable"));
        using var http = new HttpClient(handler);
        var clock = new FakeTimeProvider(BaseUtcNow);
        var service = new OpenMeteoWeatherService(http, clock);

        var first = await service.GetAsync(-33.87, 151.21);
        Assert.Single(handler.Requests);

        // 14m59s later: still cached, no HTTP request
        clock.Advance(TimeSpan.FromMinutes(14) + TimeSpan.FromSeconds(59));
        var cached = await service.GetAsync(-33.87, 151.21);
        Assert.Single(handler.Requests);
        Assert.Equal(first.Updated, cached.Updated);

        // 15m00s later while offline: attempts refresh, returns last good answer with real Updated time
        online = false;
        clock.Advance(TimeSpan.FromSeconds(1));
        var offline = await service.GetAsync(-33.87, 151.21);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(first.Updated, offline.Updated);
        Assert.Equal(first.Temperature, offline.Temperature);

        // Back online with updated data: refreshes and updates Updated
        online = true;
        var updatedNode = JsonNode.Parse(payload)!.AsObject();
        updatedNode["current"]!.AsObject()["temperature_2m"] = 25.0;
        payload = updatedNode.ToJsonString();
        var refreshed = await service.GetAsync(-33.87, 151.21);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(25.0, refreshed.Temperature);
        Assert.Equal(clock.GetUtcNow(), refreshed.Updated.ToUniversalTime());
    }

    [Fact]
    public async Task OfflineWithoutCacheThrowsAndCallerCancellationIsNotSwallowed()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse("error", HttpStatusCode.ServiceUnavailable)));
        using var http = new HttpClient(handler);
        var service = new OpenMeteoWeatherService(http, new FakeTimeProvider(BaseUtcNow));

        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetAsync(-33.87, 151.21));

        // Populate cache, then verify caller cancellation still propagates after cache expiry
        var okHandler = new StubHttpMessageHandler((_, ct) =>
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(StubHttpMessageHandler.JsonResponse(LoadFixture("sydney-summer.json")));
        });
        using var okHttp = new HttpClient(okHandler);
        var clock = new FakeTimeProvider(BaseUtcNow);
        var cachedService = new OpenMeteoWeatherService(okHttp, clock);

        await cachedService.GetAsync(-33.87, 151.21);
        clock.Advance(TimeSpan.FromMinutes(20));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cachedService.GetAsync(-33.87, 151.21, cts.Token));
    }

    [Fact]
    public async Task HandlesDaylightSavingSpringForwardTransition()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(LoadFixture("sydney-dst-spring-forward.json"))));
        using var http = new HttpClient(handler);
        var service = new OpenMeteoWeatherService(http, new FakeTimeProvider(new DateTimeOffset(2026, 10, 3, 14, 15, 0, TimeSpan.Zero)));

        var weather = await service.GetAsync(-33.87, 151.21);

        Assert.Equal(7, weather.Hours.Count);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 1, 0, 0, TimeSpan.FromHours(10)), weather.Hours[0].Time);
        Assert.Equal(new DateTimeOffset(2026, 10, 4, 3, 0, 0, TimeSpan.FromHours(11)), weather.Hours[1].Time);
        Assert.Equal(TimeSpan.FromHours(1), weather.Hours[1].Time - weather.Hours[0].Time);
        Assert.True(weather.Hours[4].IsNight); // 06:00+11:00 < sunrise 06:29+11:00
        Assert.False(weather.Hours[5].IsNight); // 07:00+11:00 >= sunrise 06:29+11:00
    }

    [Fact]
    public async Task HandlesDaylightSavingFallBackRepeatedHour()
    {
        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(LoadFixture("sydney-dst-fall-back.json"))));
        using var http = new HttpClient(handler);
        var service = new OpenMeteoWeatherService(http, new FakeTimeProvider(new DateTimeOffset(2026, 4, 4, 13, 30, 0, TimeSpan.Zero)));

        var weather = await service.GetAsync(-33.87, 151.21);

        Assert.Equal(7, weather.Hours.Count);
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 1, 0, 0, TimeSpan.FromHours(11)), weather.Hours[0].Time);
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 2, 0, 0, TimeSpan.FromHours(11)), weather.Hours[1].Time);
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 2, 0, 0, TimeSpan.FromHours(10)), weather.Hours[2].Time);
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 3, 0, 0, TimeSpan.FromHours(10)), weather.Hours[3].Time);
        Assert.Equal(TimeSpan.FromHours(1), weather.Hours[2].Time - weather.Hours[1].Time);
        Assert.Equal(TimeSpan.FromHours(1), weather.Hours[3].Time - weather.Hours[2].Time);

        // Ambiguous current time uses utc_offset_seconds to pick DST vs standard occurrence
        var dstCurrent = JsonNode.Parse(LoadFixture("sydney-dst-fall-back.json"))!.AsObject();
        dstCurrent["current"]!.AsObject()["time"] = "2026-04-05T02:30";
        dstCurrent["utc_offset_seconds"] = 39600; // AEDT (+11:00)
        var dstHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(dstCurrent.ToJsonString())));
        using var dstHttp = new HttpClient(dstHandler);
        var dstWeather = await new OpenMeteoWeatherService(dstHttp, new FakeTimeProvider(BaseUtcNow)).GetAsync(-33.87, 151.21);
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 2, 0, 0, TimeSpan.FromHours(10)), dstWeather.Hours[0].Time);

        dstCurrent["utc_offset_seconds"] = 36000; // AEST (+10:00)
        var stdHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(dstCurrent.ToJsonString())));
        using var stdHttp = new HttpClient(stdHandler);
        var stdWeather = await new OpenMeteoWeatherService(stdHttp, new FakeTimeProvider(BaseUtcNow)).GetAsync(-33.87, 151.21);
        Assert.Equal(new DateTimeOffset(2026, 4, 5, 3, 0, 0, TimeSpan.FromHours(10)), stdWeather.Hours[0].Time);
    }

    [Fact]
    public async Task FallsBackToUtcOffsetSecondsWhenTimeZoneIdIsUnknown()
    {
        var json = JsonNode.Parse(LoadFixture("tokyo-day.json"))!.AsObject();
        json["timezone"] = "Mars/Olympus_Mons";
        json["utc_offset_seconds"] = 19800; // +05:30

        var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(StubHttpMessageHandler.JsonResponse(json.ToJsonString())));
        using var http = new HttpClient(handler);
        var service = new OpenMeteoWeatherService(http, new FakeTimeProvider(BaseUtcNow));

        var weather = await service.GetAsync(28.61, 77.21);

        Assert.Equal(TimeSpan.FromMinutes(330), weather.Updated.Offset);
        Assert.All(weather.Hours, h => Assert.Equal(TimeSpan.FromMinutes(330), h.Time.Offset));
    }
}
