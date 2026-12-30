using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class ScreenTests
{
    [Theory]
    [InlineData(0, 6)]
    [InlineData(6, 6)]
    [InlineData(7, 7)]
    [InlineData(12, 7)]
    [InlineData(13, 8)]
    [InlineData(100, 22)]
    public async Task SixGoOnHomeAndTheRestFlowOn(int lights, int screens)
    {
        await using var t = await TestApp.WithLightsAsync(lights);
        Assert.Equal(screens, t.App.ScreenCount);
        Assert.Equal(lights, t.Tiles.Count());
        Assert.All(t.App.Screens.OfType<TilesScreenViewModel>(), s => Assert.InRange(s.Tiles.Count, 0, 6));
        Assert.Equal(["Routines", "Media", "Weather", "Movies & TV", "System"], t.App.Screens.TakeLast(5).Select(s => s.Title));
    }

    [Theory]
    [InlineData(7, TileSize.Half, 1, 1)]
    [InlineData(8, TileSize.Half, 2, 1)]
    [InlineData(9, TileSize.Tall, 3, 1)]
    [InlineData(10, TileSize.Quad, 2, 2)]
    [InlineData(12, TileSize.Grid, 3, 2)]
    public async Task ALightsScreenUsesThePicturedLayout(int lights, TileSize size, int columns, int rows)
    {
        await using var t = await TestApp.WithLightsAsync(lights);
        var screen = t.App.Screens.OfType<LightsViewModel>().Single();
        Assert.Equal((columns, rows), (screen.Columns, screen.Rows));
        Assert.All(screen.Tiles, tile => Assert.Equal(size, tile.Size));
    }

    [Fact]
    public async Task FiveLightsAreTwoOverThree()
    {
        await using var t = await TestApp.WithLightsAsync(11);
        var screen = t.App.Screens.OfType<LightsViewModel>().Single();
        Assert.Equal((6, 2), (screen.Columns, screen.Rows));
        Assert.Equal([3, 3, 2, 2, 2], Enumerable.Range(0, 5).Select(screen.SpanAt));
        Assert.Equal([TileSize.Quad, TileSize.Quad, TileSize.Grid, TileSize.Grid, TileSize.Grid], screen.Tiles.Select(x => x.Size));
    }

    [Fact]
    public async Task UndoingAHomeEditFromAnotherScreenGoesToHome()
    {
        await using var t = await TestApp.WithLightsAsync(8);
        t.App.ShowWeather = false;
        t.App.ScreenIndex = 2;
        t.App.Undo();
        Assert.Equal("Home", t.App.Screen.Title);
        Assert.True(t.App.ShowWeather);
        t.App.ScreenIndex = 1;
        t.App.Room.Level = 80;
        t.App.Undo();
        Assert.Equal("Lights", t.App.Screen.Title);
    }

    [Fact]
    public void SampleOptionsAreRead()
    {
        string[] args = ["Lumen.exe", "--sample", "--window", "--lights", "9"];
        Assert.True(StartupOptions.IsWindowed(args));
        Assert.False(StartupOptions.IsWindowed(["Lumen.exe", "--window"]));
        Assert.Equal(9, StartupOptions.Number(args, "--lights"));
        Assert.Null(StartupOptions.Number(args, "--battery"));
    }

    [Fact]
    public async Task SignedOutIsShownAndNothingIsRead()
    {
        var t = new TestApp();
        t.Bulbs.SignedIn = false;
        await using var _ = await t.StartAsync();
        Assert.Equal(AppState.SignedOut, t.App.State);
    }

    [Fact]
    public async Task TheRoomControlsHideOnlyOnSystem()
    {
        await using var t = await TestApp.WithLightsAsync(7);
        for (var i = 0; i < t.App.ScreenCount; i++)
        {
            t.App.ScreenIndex = i;
            Assert.Equal(t.App.Screen.Title != "System", t.App.IsRoomShown);
            Assert.Equal(t.App.Screen.Title is "Home" or "Lights", t.App.AreLightToolsShown);
        }
        t.App.ScreenIndex = -1;
        Assert.Equal("System", t.App.Screen.Title);
    }

    [Fact]
    public async Task SelectModeChangesOnlyTickedLights()
    {
        await using var t = await TestApp.WithLightsAsync(8);
        t.App.ToggleSelecting();
        Assert.False(t.App.CanUseRoom);
        t.App.SetSelected([t.Tile("l01"), t.Tile("l07")], []);
        Assert.Equal("2 selected", t.App.RoomText);
        t.App.Room.Level = 90;
        Assert.Equal(["l01", "l07"], t.Tiles.Where(x => x.Status == "90%").Select(x => x.Id));
        Assert.False(t.App.Hold(t.Tile("l01")));
        t.App.ToggleSelecting();
        Assert.All(t.Tiles, x => Assert.False(x.IsSelected));
        Assert.Equal("Room on", t.App.RoomText);
    }

    [Fact]
    public async Task HoldOpensOneLightAndChangingScreenClosesIt()
    {
        await using var t = await TestApp.WithLightsAsync(7);
        Assert.True(t.App.Hold(t.Tile("l00")));
        t.App.Tap(t.Tile("l01"));
        Assert.True(t.Tile("l01").IsOn);
        t.App.ScreenIndex = 1;
        Assert.Null(t.App.OpenLight);
    }

    [Fact]
    public async Task ASlideIsOneUndoAndUndoPutsEveryBulbBack()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        t.App.Room.Level = 60; t.App.Room.Level = 70; t.App.Room.Level = 80;
        t.Time.Now += TimeSpan.FromSeconds(5);
        t.App.Tap(t.Tile("l00"));
        t.App.Undo();
        Assert.Equal(["80%", "80%"], t.Tiles.Select(x => x.Status));
        t.App.Undo();
        Assert.Equal(["50%", "50%"], t.Tiles.Select(x => x.Status));
        Assert.False(t.App.CanUndo);
        t.App.Redo(); t.App.Redo();
        Assert.Equal(["Off", "80%"], t.Tiles.Select(x => x.Status));
        Assert.False(t.App.CanRedo);
        await t.Ui.UntilAsync(() => t.Bulbs.Bulbs["b00"].State is { IsOn: false, Brightness: 80 });
    }

    [Fact]
    public async Task UndoStaysInStepPastTheLimit()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.App.ShowWeather = false;
        for (var i = 0; i < 60; i++) { t.App.Tap(t.Tile("l00")); t.Time.Now += TimeSpan.FromSeconds(5); }
        var undone = 0;
        while (t.App.CanUndo) { t.App.Undo(); undone++; }
        Assert.Equal(51, undone);
        Assert.True(t.App.ShowWeather);
    }

    [Fact]
    public async Task HomeEditsAreSavedAndCanBeUndone()
    {
        await using var t = await TestApp.WithLightsAsync(8);
        t.App.ScreenIndex = 1;
        t.App.StartEditing();
        Assert.Equal(0, t.App.ScreenIndex);
        t.App.Home.Tiles.Move(0, 2);
        t.App.KeepOrder();
        Assert.Equal(["l01", "l02", "l00", "l03", "l04", "l05"], t.Settings.Saved.PinnedLightIds);

        var choose = t.App.ChooseLights();
        Assert.Equal("6 of 6 pinned", choose.Count);
        Assert.False(choose.Choices[7].CanChange);
        choose.Choices[1].IsPinned = false;
        choose.Choices[7].IsPinned = true;
        choose.Undo(); choose.Redo();
        t.App.KeepChoice(choose);
        Assert.Equal(["l02", "l00", "l03", "l04", "l05", "l07"], t.App.Home.Tiles.Select(x => x.Id));

        t.App.Undo(); t.App.Undo();
        Assert.Equal(["l00", "l01", "l02", "l03", "l04", "l05"], t.App.Home.Tiles.Select(x => x.Id));
        t.App.StopEditing();
        Assert.True(t.App.AreLightToolsShown);
    }

    [Fact]
    public async Task WeatherShowsTheNextFiveHoursAndSurvivesAFailure()
    {
        var t = new TestApp();
        t.Settings = new FakeSettings(new Settings { Latitude = 1, Longitude = 2 });
        var hour = new DateTimeOffset(2026, 12, 28, 21, 0, 0, TimeSpan.Zero);
        t.Weather.Next = new Weather(20.6, Sky.Clear, true, 29.2, 16.8, 0, 12,
            [.. Enumerable.Range(0, 24).Select(i => new HourForecast(hour.AddHours(i), 20 - i, Sky.Clear, true))], [], hour);
        await using var _ = await t.StartAsync();
        await t.Ui.UntilAsync(() => t.App.Weather.HasForecast);
        var w = t.App.Weather;
        Assert.Equal(("21°", "Clear", "H 29°  L 17°"), (w.Temperature, w.Condition, w.HighLow));
        Assert.Equal(["10 pm", "11 pm", "12 am", "1 am", "2 am"], w.Hours.Select(h => h.Time));
        Assert.True(t.App.Home.IsWeatherShown);

        t.Weather.Next = null;
        t.Time.Now += TimeSpan.FromMinutes(61);
        t.App.Tick();
        await t.Ui.UntilAsync(() => t.Weather.Calls == 2);
        Assert.True(t.App.Home.IsWeatherShown);
        Assert.Equal("11 pm", w.Hours[0].Time);
        t.App.ShowWeather = false;
        Assert.False(t.App.Home.IsWeatherShown);
    }

    [Fact]
    public async Task TheClockAndGreetingFollowTheTime()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        Assert.Equal("9:12 pm · Monday 28 December", t.App.Home.TimeAndDate);
        Assert.Equal("Good evening", t.App.Home.Greeting);
        Assert.Equal(TimeSpan.FromSeconds(30), t.App.Tick());
        t.Time.Now = t.Time.Now.AddHours(10);
        t.App.Wake();
        Assert.Equal("Good morning", t.App.Home.Greeting);
        Assert.Equal(1, t.Checks);
    }

    [Theory]
    [InlineData(86, false, BatteryLevel.Normal, "")]
    [InlineData(30, false, BatteryLevel.Normal, "")]
    [InlineData(29, false, BatteryLevel.Low, "Low battery (29%)")]
    [InlineData(15, false, BatteryLevel.Low, "Low battery (15%)")]
    [InlineData(14, false, BatteryLevel.VeryLow, "Battery very low (14%)")]
    [InlineData(24, false, BatteryLevel.Low, "Low battery (24%)")]
    [InlineData(9, false, BatteryLevel.VeryLow, "Battery very low (9%)")]
    [InlineData(20, true, BatteryLevel.Charging, "")]
    [InlineData(null, false, BatteryLevel.None, "")]
    public async Task BatteryWarnings(int? percent, bool charging, BatteryLevel level, string title)
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.Device.Set(new DeviceStatus(WifiLevel.Weak, percent, charging));
        t.Ui.Run();
        Assert.Equal((level, title, title != ""), (t.App.Status.Battery, t.App.Status.WarningTitle, t.App.Status.HasWarning));
    }

    [Theory]
    [InlineData(1, 86, 86, false)]
    [InlineData(0, 50, 50, false)]
    [InlineData(9, 40, 40, true)]
    [InlineData(128, 255, null, false)]
    [InlineData(255, 70, 70, false)]
    [InlineData(255, 255, null, false)]
    public void TheBatteryIsReadFromWindows(byte flag, byte percent, int? battery, bool charging) =>
        Assert.Equal((battery, charging), DeviceStatus.FromWindowsPower(flag, percent));

    [Fact]
    public async Task SampleModeMatchesThePictures()
    {
        Assert.True(StartupOptions.IsSample(["Lumen.exe", "--sample"]));
        var ui = new FakeUi();
        await using var app = new AppViewModel(Sample.SampleHome.Create(), ui);
        _ = app.StartAsync();
        await ui.UntilAsync(() => app.State == AppState.Ready && app.Home.Tiles.All(t => t.Status != ""));
        Assert.Equal("9:12 pm · Monday 28 December", app.Home.TimeAndDate);
        Assert.Equal(["80%", "65%", "100%", "40%", "Could not connect", "Off"], app.Home.Tiles.Select(t => t.Status));
        Assert.Equal(7, app.ScreenCount);
        await ui.UntilAsync(() => app.Home.IsWeatherShown);
        Assert.Equal(["20°", "19°", "19°", "18°", "18°"], app.Weather.Hours.Select(h => h.Temperature));
    }

    [Fact]
    public void TheMoodFollowsTheWeatherAndThenTheClock()
    {
        Assert.Equal(Look.DayTime.Night, Look.Mood.At(12, Lumen.Core.Sky.Rain, isNight: true, isSunset: false).Time);
        Assert.Equal(Look.DayTime.Sunset, Look.Mood.At(19, Lumen.Core.Sky.Clear, isNight: false, isSunset: true).Time);
        Assert.Equal(Look.DayTime.Dawn, Look.Mood.At(7, Lumen.Core.Sky.Clear, isNight: false, isSunset: false).Time);
        Assert.Equal(Look.DayTime.Day, Look.Mood.At(13, null, isNight: false, isSunset: false).Time);
        Assert.Equal(Look.DayTime.Night, Look.Mood.At(23, null, isNight: false, isSunset: false).Time);
    }

    [Fact]
    public void TheBackdropFillsTheScreen()
    {
        var pixels = Look.Backdrop.Draw(1280, 805, new(Look.DayTime.Sunset, Lumen.Core.Sky.Clear));
        Assert.Equal(1280 * 805 * 4, pixels.Length);
        // Orange low down at sunset, and blue on a clear day. Bytes are blue, green, red.
        var orange = pixels.AsSpan((540 * 1280 + 4) * 4, 3);
        Assert.True(orange[2] > 200 && orange[0] < 100);
        var day = Look.Backdrop.Draw(1280, 805, new(Look.DayTime.Day, Lumen.Core.Sky.Clear)).AsSpan((400 * 1280 + 640) * 4, 3);
        Assert.True(day[0] > 180 && day[2] < 90);
        if (Environment.GetEnvironmentVariable("LUMEN_BACKDROP") is { } path) File.WriteAllBytes(path, pixels);
    }

    [Fact]
    public async Task PagesStartInTheUsualOrderAndCanBeMoved()
    {
        await using var t = await TestApp.WithLightsAsync(8);
        string[] Titles() => [.. t.App.Screens.Select(s => s.Title)];
        Assert.Equal(["Home", "Lights", "Routines", "Media", "Weather", "Movies & TV", "System"], Titles());

        t.App.KeepPageOrder([AppPage.Weather, AppPage.Home, AppPage.Routines, AppPage.Movies, AppPage.System, AppPage.Music]);
        Assert.Equal(["Weather", "Home", "Lights", "Routines", "Movies & TV", "System", "Media"], Titles());
        Assert.Equal("Home", t.App.Screen.Title);
        Assert.Equal("Weather, Home, Routines, Movies & TV, System, Media", t.App.PagesText);
        await t.Ui.UntilAsync(() => t.Settings.Saved.PageOrder.Count == 6);
    }

    [Fact]
    public void ADamagedPageOrderStillHasEveryPage() =>
        Assert.Equal([AppPage.Music, AppPage.Home, AppPage.Routines, AppPage.Weather, AppPage.Movies, AppPage.System], PageOrder.From(["Music", "Nothing", "Music"]));

    [Fact]
    public async Task WeatherAndMusicOnHomeOpenTheirPages()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        t.App.OpenPage(AppPage.Weather);
        Assert.Equal("Weather", t.App.Screen.Title);
        t.App.OpenPage(AppPage.Music);
        Assert.Equal("Media", t.App.Screen.Title);
        t.App.StartEditing();
        t.App.OpenPage(AppPage.Weather);
        Assert.Equal("Home", t.App.Screen.Title);
    }
}
