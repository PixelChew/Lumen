using Lumen.Core;
using Lumen.Presentation.Screens;
using Lumen.Services.Places;
using Windows.Devices.Geolocation;

namespace Lumen.App.Platform;

/// <summary>Finds this device through Windows, names it, and finds towns through Open-Meteo.</summary>
internal sealed class WindowsPlaces(OpenMeteoPlaceSearch search, PlaceNames names) : IPlaceService
{
    public Task<IReadOnlyList<Place>> SearchAsync(string text, CancellationToken ct = default) => search.SearchAsync(text, ct);

    public async Task<Place?> FindMeAsync(CancellationToken ct = default)
    {
        if (await Geolocator.RequestAccessAsync().AsTask(ct) != GeolocationAccessStatus.Allowed) return null;
        // A forecast needs only the suburb.
        var found = await new Geolocator { DesiredAccuracyInMeters = 3000 }.GetGeopositionAsync().AsTask(ct);
        var at = found.Coordinate.Point.Position;
        var (latitude, longitude) = (Math.Round(at.Latitude, 2), Math.Round(at.Longitude, 2));
        return await names.FindAsync(latitude, longitude, ct) ?? new Place(SetupViewModel.MyLocation, "", latitude, longitude);
    }
}
