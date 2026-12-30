using System.Text.Json.Serialization;

namespace Lumen.Services.Weather;

internal sealed class OpenMeteoResponse
{
    [JsonPropertyName("utc_offset_seconds")]
    public int? UtcOffsetSeconds { get; init; }

    [JsonPropertyName("timezone")]
    public string? Timezone { get; init; }

    [JsonPropertyName("current")]
    public OpenMeteoCurrent? Current { get; init; }

    [JsonPropertyName("hourly")]
    public OpenMeteoHourly? Hourly { get; init; }

    [JsonPropertyName("daily")]
    public OpenMeteoDaily? Daily { get; init; }
}

internal sealed class OpenMeteoCurrent
{
    [JsonPropertyName("time")]
    public string? Time { get; init; }

    [JsonPropertyName("temperature_2m")]
    public double? Temperature2m { get; init; }

    [JsonPropertyName("weather_code")]
    public int? WeatherCode { get; init; }

    [JsonPropertyName("is_day")]
    public int? IsDay { get; init; }

    [JsonPropertyName("wind_speed_10m")]
    public double? WindSpeed10m { get; init; }
}

internal sealed class OpenMeteoHourly
{
    [JsonPropertyName("time")]
    public string?[]? Time { get; init; }

    [JsonPropertyName("temperature_2m")]
    public double?[]? Temperature2m { get; init; }

    [JsonPropertyName("weather_code")]
    public int?[]? WeatherCode { get; init; }

    [JsonPropertyName("precipitation_probability")]
    public int?[]? PrecipitationProbability { get; init; }
}

internal sealed class OpenMeteoDaily
{
    [JsonPropertyName("time")]
    public string?[]? Time { get; init; }

    [JsonPropertyName("weather_code")]
    public int?[]? WeatherCode { get; init; }

    [JsonPropertyName("temperature_2m_max")]
    public double?[]? Temperature2mMax { get; init; }

    [JsonPropertyName("temperature_2m_min")]
    public double?[]? Temperature2mMin { get; init; }

    [JsonPropertyName("sunrise")]
    public string?[]? Sunrise { get; init; }

    [JsonPropertyName("sunset")]
    public string?[]? Sunset { get; init; }

    [JsonPropertyName("precipitation_probability_max")]
    public int?[]? PrecipitationProbabilityMax { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = false,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(OpenMeteoResponse))]
internal sealed partial class OpenMeteoJsonContext : JsonSerializerContext;
