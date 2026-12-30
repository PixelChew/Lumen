using System.Text.Json;
using System.Text.Json.Serialization;
using Lumen.Core;

namespace Lumen.Services.Places;

/// <summary>Finds towns by name with the same free service as the weather. Only the typed name is sent.</summary>
public sealed class OpenMeteoPlaceSearch(HttpClient http)
{
    private const string Address = "https://geocoding-api.open-meteo.com/v1/search?count=6&language=en&format=json&name=";

    public async Task<IReadOnlyList<Place>> SearchAsync(string text, CancellationToken ct = default)
    {
        text = text.Trim();
        if (text.Length < 2) return [];
        using var response = await http.GetAsync(new Uri(Address + Uri.EscapeDataString(text)), ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var found = await JsonSerializer.DeserializeAsync(stream, PlacesJson.Default.PlacesResponse, ct).ConfigureAwait(false);
        return [.. (found?.Results ?? [])
            .Where(r => r is { Name: not null, Latitude: not null, Longitude: not null })
            .Select(r => new Place(r.Name!, string.Join(", ", new[] { r.Region, r.Country }.Where(s => !string.IsNullOrEmpty(s))),
                r.Latitude!.Value, r.Longitude!.Value))];
    }
}

internal sealed class PlacesResponse
{
    [JsonPropertyName("results")] public PlaceResult[]? Results { get; set; }
}

internal sealed class PlaceResult
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("admin1")] public string? Region { get; set; }
    [JsonPropertyName("country")] public string? Country { get; set; }
    [JsonPropertyName("latitude")] public double? Latitude { get; set; }
    [JsonPropertyName("longitude")] public double? Longitude { get; set; }
}

[JsonSerializable(typeof(PlacesResponse))]
internal sealed partial class PlacesJson : JsonSerializerContext;