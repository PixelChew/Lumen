using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lumen.Core;

namespace Lumen.Services.Places;

/// <summary>
/// Names the place this device is in, with BigDataCloud's free lookup. Open-Meteo cannot do this.
/// It is asked only when "Use my location" is pressed, with coordinates rounded to about a kilometre.
/// </summary>
public sealed class PlaceNames(HttpClient http)
{
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(6);

    /// <summary>Null when the name cannot be found. The coordinates still work for the weather.</summary>
    public async Task<Place?> FindAsync(double latitude, double longitude, CancellationToken ct = default)
    {
        var (north, east) = (Math.Round(latitude, 2), Math.Round(longitude, 2));
        var address = string.Create(CultureInfo.InvariantCulture,
            $"https://api.bigdatacloud.net/data/reverse-geocode-client?latitude={north}&longitude={east}&localityLanguage=en");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Longest);
        try
        {
            using var response = await http.GetAsync(new Uri(address), limit.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            var found = await JsonSerializer.DeserializeAsync(stream, PlaceNamesJson.Default.PlaceNameResponse, limit.Token).ConfigureAwait(false);
            string[] parts = [.. new[] { found?.Locality, found?.City, found?.Region }.OfType<string>().Where(s => s.Length > 0).Distinct()];
            return parts.Length == 0 ? null : new Place(parts[0], string.Join(", ", parts[1..]), north, east);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            Log.Warning("Weather", $"Could not name this device's location ({e.GetType().Name})");
            return null;
        }
    }
}

internal sealed class PlaceNameResponse
{
    [JsonPropertyName("locality")] public string? Locality { get; set; }
    [JsonPropertyName("city")] public string? City { get; set; }
    [JsonPropertyName("principalSubdivision")] public string? Region { get; set; }
}

[JsonSerializable(typeof(PlaceNameResponse))]
internal sealed partial class PlaceNamesJson : JsonSerializerContext;
