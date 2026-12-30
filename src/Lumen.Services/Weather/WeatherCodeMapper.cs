using Lumen.Core;

namespace Lumen.Services.Weather;

/// <summary>Maps Open-Meteo WMO weather interpretation codes to <see cref="Sky"/>.</summary>
public static class WeatherCodeMapper
{
    public static Sky ToSky(int wmoCode) => wmoCode switch
    {
        0 => Sky.Clear,
        1 or 2 => Sky.PartlyCloudy,
        3 => Sky.Cloudy,
        45 or 48 => Sky.Fog,
        51 or 53 or 55 or 56 or 57 => Sky.Rain,
        61 or 63 or 65 or 66 or 67 => Sky.Rain,
        71 or 73 or 75 or 77 => Sky.Snow,
        80 or 81 or 82 => Sky.Rain,
        85 or 86 => Sky.Snow,
        95 or 96 or 99 => Sky.Storm,
        _ => Sky.Cloudy,
    };
}
