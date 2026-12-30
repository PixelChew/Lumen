using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Tests;

public class LightTests
{
    [Fact]
    public async Task ATapShowsAtOnceAndIsSent()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.Bulbs.Hold = new();
        var tile = t.Tile("l00");

        t.App.Tap(tile);

        Assert.False(tile.IsOn);
        Assert.Equal("Off", tile.Status);
        await t.SettledAsync(1);
        Assert.Equal(new LightChange { IsOn = false }, t.Bulbs.Sent.Single().Change);
        t.Bulbs.Hold.SetResult();
        await t.Ui.UntilAsync(() => t.Bulbs.Bulbs["b00"].State is { IsOn: false });
        Assert.False(tile.IsOn);
    }

    [Theory]
    [InlineData(64, 60)]
    [InlineData(65, 70)]
    [InlineData(100, 100)]
    public async Task BrightnessMovesInTens(double asked, int sent)
    {
        await using var t = await TestApp.WithLightsAsync(1);
        var tile = t.Tile("l00");
        tile.Controls.Level = asked;
        Assert.Equal(sent, tile.Controls.Level);
        await t.SettledAsync(1);
        Assert.Equal(new LightChange { IsOn = true, Brightness = sent }, t.Bulbs.Sent.Single().Change);
    }

    [Fact]
    public async Task OnlyANewStepIsSent()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        var controls = t.Tile("l00").Controls;
        controls.Level = 51;
        controls.Level = 48;
        controls.Level = 50;
        await Task.Delay(30);
        t.Ui.Run();
        Assert.Empty(t.Bulbs.Sent);
    }

    [Fact]
    public async Task AFastSlideKeepsOnlyTheNewestStepButNeverLosesAColour()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.Bulbs.Hold = new();
        var tile = t.Tile("l00");
        tile.Controls.Level = 60;
        await t.SettledAsync(1);
        tile.Controls.Level = 70;
        tile.Controls.Pick(tile.Controls.Swatches[2]);
        tile.Controls.Level = 80;
        tile.Controls.Level = 90;
        Assert.Equal("90%", tile.Status);
        t.Bulbs.Hold.SetResult();
        await t.SettledAsync(2);
        await t.Ui.UntilAsync(() => t.Bulbs.Bulbs["b00"].State!.Brightness == 90);
        Assert.Equal(2, t.Bulbs.Sent.Count);
        var last = t.Bulbs.Sent.Last().Change;
        var green = Palette.Colours[2];
        Assert.Equal((90, (green.R, green.G, green.B)), (last.Brightness, last.Colour!.Value));
        Assert.Equal(green, tile.Icon.Colour);
    }

    [Fact]
    public async Task AnOldReportDoesNotMoveTheSliderWhileSending()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.Bulbs.Hold = new();
        var tile = t.Tile("l00");
        tile.Controls.Level = 80;
        t.Bulbs.Report(t.Bulbs.Bulbs["b00"] with { });
        t.Ui.Run();
        Assert.Equal(80, tile.Controls.Level);
        t.Bulbs.Hold.SetResult();
    }

    [Fact]
    public async Task TheScreenIsCorrectedWhenTheBulbDiffers()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.Bulbs.Twist = s => s with { Brightness = 30 };
        var tile = t.Tile("l00");
        tile.Controls.Level = 80;
        Assert.Equal("80%", tile.Status);
        await t.Ui.UntilAsync(() => tile.Status == "30%");
        Assert.Equal(30, tile.Controls.Level);
    }

    [Fact]
    public async Task ChangingBrightnessOrColourTurnsALightOnAndZeroTurnsItOff()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        var tile = t.Tile("l00");
        tile.Controls.Level = 0;
        Assert.False(tile.IsOn);
        tile.Controls.Level = 40;
        Assert.True(tile.IsOn);
        tile.Toggle();
        Assert.False(tile.IsOn);
        tile.Controls.Pick(tile.Controls.Swatches[0]);
        Assert.True(tile.IsOn);
    }

    [Fact]
    public async Task AFailedSendShowsCouldNotConnectUntilTheBulbIsHeardFrom()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        t.Bulbs.Refuse = true;
        var tile = t.Tile("l00");
        t.App.Tap(tile);
        await t.Ui.UntilAsync(() => tile.HasProblem);
        Assert.Equal("Could not connect", tile.Status);
        t.Bulbs.Report(t.Bulbs.Bulbs["b00"]);
        t.Ui.Run();
        Assert.Equal("50%", tile.Status);
    }

    [Fact]
    public async Task LosingTheConnectionMarksEveryLight()
    {
        await using var t = await TestApp.WithLightsAsync(2);
        t.Bulbs.Connection(ConnectionStatus.Offline);
        t.Ui.Run();
        Assert.All(t.Tiles, tile => Assert.Equal("Could not connect", tile.Status));
        t.Bulbs.Connection(ConnectionStatus.Connected);
        await t.Ui.UntilAsync(() => t.Tiles.All(tile => tile.Status == "50%"));
    }

    [Fact]
    public async Task AGroupActsAsOneLightOfAnySize()
    {
        var t = new TestApp();
        var ids = Enumerable.Range(0, 25).Select(i => $"g{i:00}").ToList();
        foreach (var id in ids) t.Bulbs.Add(id, isOn: id == "g07", brightness: 40);
        t.Bulbs.Add("g24", isReachable: false);
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("group", "Everything", ids)] });
        await using var _ = await t.StartAsync();
        var tile = t.Tile("group");
        Assert.Equal((true, "40%", false), (tile.IsOn, tile.Status, tile.HasProblem));

        tile.Controls.Level = 70;
        await t.SettledAsync(25);
        await t.Ui.UntilAsync(() => ids.Take(24).All(id => t.Bulbs.Bulbs[id].State is { IsOn: true, Brightness: 70 }));

        t.App.Tap(tile);
        await t.Ui.UntilAsync(() => ids.Take(24).All(id => !t.Bulbs.Bulbs[id].State!.IsOn));
        Assert.Equal("Off", tile.Status);
    }

    [Fact]
    public async Task TheRoomSliderLeavesUnlitLightsOffAndComesBackFromZero()
    {
        await using var t = await TestApp.WithLightsAsync(3);
        t.App.Tap(t.Tile("l02"));
        t.App.Room.Level = 80;
        Assert.False(t.Tile("l02").IsOn);
        Assert.Equal("80%", t.App.Room.LevelText);
        t.App.Room.Level = 0;
        Assert.Equal("Room off", t.App.RoomText);
        t.App.Room.Level = 30;
        Assert.Equal(["l00", "l01"], t.Tiles.Where(x => x.IsOn).Select(x => x.Id));
        t.App.Room.TogglePower();
        t.App.Room.TogglePower();
        Assert.All(t.Tiles, tile => Assert.True(tile.IsOn));
        Assert.Equal("Room on", t.App.RoomText);
    }

    [Fact]
    public async Task ThePanelOpensOnTheSameSwatchesAsTheSidebar()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        var tile = t.Tile("l00");
        t.App.Room.ModeIndex = 1;
        t.App.Hold(tile);
        Assert.Equal(1, tile.Controls.ModeIndex);
        t.App.CloseLight();
        t.App.Room.ModeIndex = 0;
        tile.Controls.Pick(new Swatch("White", default, 100));
        t.App.Hold(tile);
        Assert.Equal(0, tile.Controls.ModeIndex);
    }

    [Fact]
    public async Task WhitesAreSentAsWarmthAndTheRingFollows()
    {
        await using var t = await TestApp.WithLightsAsync(1);
        var tile = t.Tile("l00");
        Assert.True(t.App.Hold(tile));
        Assert.Equal(0, tile.Controls.ModeIndex);
        tile.Controls.ModeIndex = 1;
        tile.Controls.Pick(tile.Controls.Swatches[4]);
        Assert.Equal(["White 5"], tile.Controls.Swatches.Where(s => s.IsSelected).Select(s => s.Name));
        await t.SettledAsync(1);
        Assert.Equal(new LightChange { IsOn = true, Warmth = 100 }, t.Bulbs.Sent.Single().Change);
        Assert.Equal(Palette.Whites[4], tile.Icon.Colour);
    }
}
