using Lumen.Core;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class WeatherTests
{
    private static readonly DateTimeOffset Hour = new(2026, 12, 28, 21, 0, 0, TimeSpan.Zero);

    private static async Task<TestApp> ShowingAsync(Sky sky, bool isNight = false, bool darkNextHour = false)
    {
        var t = new TestApp();
        t.Settings = new FakeSettings(new Settings { Latitude = 1, Longitude = 2 });
        var today = DateOnly.FromDateTime(Hour.DateTime);
        t.Weather.Next = new Weather(20, sky, isNight, 25, 15, 10, 12,
            [.. Enumerable.Range(0, 24).Select(i => new HourForecast(Hour.AddHours(i), 20, sky, darkNextHour))],
            [.. Enumerable.Range(0, 8).Select(i => new DayForecast(today.AddDays(i), 25 + i, 15, sky))], Hour);
        await t.StartAsync();
        await t.Ui.UntilAsync(() => t.App.Weather.HasForecast);
        return t;
    }

    [Theory]
    [InlineData(Sky.Clear, false, true, true, "Sunset")]
    [InlineData(Sky.PartlyCloudy, false, true, true, "Sunset")]
    [InlineData(Sky.Clear, false, false, false, "Sunny")]
    [InlineData(Sky.Clear, true, true, false, "Clear")]
    [InlineData(Sky.Cloudy, false, true, false, "Overcast")]
    [InlineData(Sky.Cloudy, true, true, false, "Cloudy")]
    [InlineData(Sky.Storm, false, false, false, "Thunderstorm")]
    public async Task TheWordingFitsTheSkyAndTheLight(Sky sky, bool isNight, bool darkNextHour, bool isSunset, string words)
    {
        await using var t = await ShowingAsync(sky, isNight, darkNextHour);
        Assert.Equal((isSunset, words), (t.App.Weather.IsSunset, t.App.Weather.Condition));
    }

    [Fact]
    public async Task TheWeatherScreenHasSevenHoursAndFiveDays()
    {
        await using var t = await ShowingAsync(Sky.Clear);
        var w = t.App.Weather;
        Assert.Equal(WeatherViewModel.HoursOnScreen, w.MoreHours.Count);
        Assert.Equal(["10 pm", "11 pm", "12 am", "1 am", "2 am", "3 am", "4 am"], w.MoreHours.Select(h => h.Time));
        Assert.Equal(["Tue", "Wed", "Thu", "Fri", "Sat"], w.Days.Select(d => d.Name));
        Assert.Equal(("26°", "15°"), (w.Days[0].High, w.Days[0].Low));
        Assert.Equal(("10%", "12 km/h"), (w.Rain, w.Wind));
    }
}
