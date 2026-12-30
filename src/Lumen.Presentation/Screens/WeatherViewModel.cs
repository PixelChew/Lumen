using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;

namespace Lumen.Presentation.Screens;

public sealed record HourViewModel(string Time, string Temperature, Sky Sky, bool IsNight);

public sealed record DayViewModel(string Name, string High, string Low, Sky Sky);

/// <summary>The weather, for the widget on Home and the Weather screen.</summary>
public sealed partial class WeatherViewModel : ObservableObject
{
    public const int HoursShown = 5;
    public const int HoursOnScreen = 7;
    public const int DaysShown = 5;

    /// <summary>False until there is a location and the first forecast has arrived.</summary>
    [ObservableProperty] public partial bool HasForecast { get; private set; }
    [ObservableProperty] public partial string Temperature { get; private set; } = "";
    [ObservableProperty] public partial string Condition { get; private set; } = "";
    [ObservableProperty] public partial string HighLow { get; private set; } = "";
    [ObservableProperty] public partial Sky Sky { get; private set; }
    [ObservableProperty] public partial bool IsNight { get; private set; }
    /// <summary>The last hour of daylight.</summary>
    [ObservableProperty] public partial bool IsSunset { get; private set; }
    [ObservableProperty] public partial string Rain { get; private set; } = "";
    [ObservableProperty] public partial string Wind { get; private set; } = "";
    [ObservableProperty] public partial IReadOnlyList<HourViewModel> Hours { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<HourViewModel> MoreHours { get; private set; } = [];
    [ObservableProperty] public partial IReadOnlyList<DayViewModel> Days { get; private set; } = [];

    internal void Show(Weather weather, DateTimeOffset now)
    {
        Temperature = Degrees(weather.Temperature);
        var next = weather.Hours.Where(h => h.Time > now).Take(HoursOnScreen).ToList();
        IsSunset = !weather.IsNight && weather.Sky is Sky.Clear or Sky.PartlyCloudy && next is [{ IsNight: true }, ..];
        Condition = IsSunset ? "Sunset" : Describe(weather.Sky, weather.IsNight);
        Rain = $"{weather.RainChance}%";
        Wind = $"{(int)Math.Round(weather.Wind, MidpointRounding.AwayFromZero)} km/h";
        HighLow = $"H {Degrees(weather.High)}  L {Degrees(weather.Low)}";
        Sky = weather.Sky;
        IsNight = weather.IsNight;
        var hours = next.Select(h => new HourViewModel(Clock.Hour(h.Time), Degrees(h.Temperature), h.Sky, h.IsNight)).ToList();
        if (!hours.SequenceEqual(MoreHours)) (MoreHours, Hours) = (hours, [.. hours.Take(HoursShown)]);
        var today = DateOnly.FromDateTime(now.DateTime);
        var days = weather.Days.Where(d => d.Date > today).Take(DaysShown)
            .Select(d => new DayViewModel(d.Date.ToString("ddd", CultureInfo.InvariantCulture), Degrees(d.High), Degrees(d.Low), d.Sky)).ToList();
        if (!days.SequenceEqual(Days)) Days = days;
        HasForecast = true;
    }

    internal static string Describe(Sky sky, bool isNight) => sky switch
    {
        Sky.Clear => isNight ? "Clear" : "Sunny",
        Sky.PartlyCloudy => "Partly cloudy",
        Sky.Cloudy => isNight ? "Cloudy" : "Overcast",
        Sky.Fog => "Fog",
        Sky.Rain => "Rain",
        Sky.Storm => "Thunderstorm",
        _ => "Snow",
    };

    private static string Degrees(double value)
    {
        var whole = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return whole.ToString(CultureInfo.InvariantCulture) + "°";
    }
}

internal static class Clock
{
    public static string Hour(DateTimeOffset time) => time.ToString("h tt", CultureInfo.InvariantCulture).ToLowerInvariant();

    public static string Line(DateTimeOffset time) =>
        time.ToString("h:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant()
        + " · " + time.ToString("dddd d MMMM", CultureInfo.InvariantCulture);
}
