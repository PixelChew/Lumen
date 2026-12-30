using System.Globalization;
using System.Text.Json;
using Lumen.Core;

namespace Lumen.Services.Weather;

/// <summary>
/// Fetches weather forecasts from Open-Meteo's keyless forecast API.
/// Rounds coordinates to two decimal places before sending and never logs them.
/// </summary>
public sealed class OpenMeteoWeatherService : IWeatherService
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(15);

    private const string ForecastBaseUrl = "https://api.open-meteo.com/v1/forecast";
    private const string ForecastQuerySuffix =
        "&current=temperature_2m,weather_code,is_day,wind_speed_10m" +
        "&hourly=temperature_2m,weather_code,precipitation_probability" +
        "&daily=weather_code,temperature_2m_max,temperature_2m_min,sunrise,sunset,precipitation_probability_max" +
        "&temperature_unit=celsius&wind_speed_unit=kmh&timezone=auto&forecast_days=7";

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CacheEntry? _cache;

    private sealed record CacheEntry(double Latitude, double Longitude, Lumen.Core.Weather Weather);

    public OpenMeteoWeatherService(HttpClient httpClient, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<Lumen.Core.Weather> GetAsync(double latitude, double longitude, CancellationToken ct = default)
    {
        ValidateCoordinates(latitude, longitude);
        var roundedLat = RoundCoordinate(latitude);
        var roundedLon = RoundCoordinate(longitude);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var cached = GetMatchingCache(roundedLat, roundedLon);
            if (cached is not null && (_timeProvider.GetUtcNow() - cached.Updated) < CacheDuration)
            {
                return cached;
            }

            try
            {
                var uri = BuildRequestUri(roundedLat, roundedLon);
                using var response = await _httpClient.GetAsync(uri, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var payload = await JsonSerializer.DeserializeAsync(
                    stream,
                    OpenMeteoJsonContext.Default.OpenMeteoResponse,
                    ct).ConfigureAwait(false);

                if (payload is null)
                {
                    throw new InvalidDataException("Open-Meteo returned an empty JSON response.");
                }

                var weather = OpenMeteoParser.Parse(payload, _timeProvider.GetUtcNow());
                _cache = new CacheEntry(roundedLat, roundedLon, weather);
                return weather;
            }
            catch (Exception ex) when (cached is not null && IsRecoverableFetchFailure(ex, ct))
            {
                // The kind of error only. The details can name the request.
                Log.Warning("Weather", $"Could not fetch. Showing the last forecast ({ex.GetType().Name})");
                return cached;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Rounds a latitude or longitude to two decimal places and normalises -0.0 to 0.0.</summary>
    public static double RoundCoordinate(double value)
    {
        var rounded = Math.Round(value, 2, MidpointRounding.AwayFromZero);
        return rounded == 0 ? 0 : rounded;
    }

    private Lumen.Core.Weather? GetMatchingCache(double roundedLat, double roundedLon)
    {
        var entry = _cache;
        return entry is not null && entry.Latitude == roundedLat && entry.Longitude == roundedLon
            ? entry.Weather
            : null;
    }

    private static Uri BuildRequestUri(double roundedLat, double roundedLon)
    {
        var lat = roundedLat.ToString("0.00", CultureInfo.InvariantCulture);
        var lon = roundedLon.ToString("0.00", CultureInfo.InvariantCulture);
        return new Uri($"{ForecastBaseUrl}?latitude={lat}&longitude={lon}{ForecastQuerySuffix}", UriKind.Absolute);
    }

    private static void ValidateCoordinates(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), "Latitude must be between -90 and 90.");
        }

        if (!double.IsFinite(longitude) || longitude is < -180 or > 180)
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), "Longitude must be between -180 and 180.");
        }
    }

    private static bool IsRecoverableFetchFailure(Exception ex, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return false;
        }

        return ex is HttpRequestException
            or TaskCanceledException
            or TimeoutException
            or IOException
            or JsonException
            or FormatException
            or InvalidDataException;
    }
}
