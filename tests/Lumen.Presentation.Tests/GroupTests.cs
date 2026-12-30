using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Tests;

public class GroupTests
{
    private static readonly Rgb Red = new(255, 0, 0), Green = new(0, 255, 0), Blue = new(0, 0, 255);

    private static async Task<TestApp> WithGroupAsync(params (string Id, Rgb Colour, bool IsOn)[] bulbs)
    {
        var t = new TestApp();
        foreach (var (id, colour, isOn) in bulbs) t.Bulbs.Add(id, isOn, colour: colour);
        t.Settings = new FakeSettings(new Settings
        {
            Lights = [new Light("g", "Group", [.. bulbs.Select(b => b.Id)])],
            BulbNames = new Dictionary<string, string> { [bulbs[0].Id] = "Left" },
        });
        await t.StartAsync();
        return t;
    }

    private static Task<TestApp> ThreeAsync() => WithGroupAsync(("a", Red, true), ("b", Green, false), ("c", Blue, true));

    [Fact]
    public async Task DiscsShowEachLightsOwnColourAndWhetherItIsOff()
    {
        await using var t = await ThreeAsync();
        var tile = t.Tile("g");
        Assert.Equal([true, false, true], tile.Discs.Select(d => d.IsOn));
        Assert.Equal(Red, tile.Discs[0].Colour);
        Assert.Equal(LightAppearance.Off, tile.Discs[1]);
        Assert.Equal(Blue, tile.Discs[2].Colour);
        t.App.Tap(tile);
        Assert.All(tile.Discs, d => Assert.False(d.IsOn));
    }

    [Fact]
    public async Task TappingACircleSwitchesOnlyThatLight()
    {
        await using var t = await ThreeAsync();
        var tile = t.Tile("g");
        t.App.Tap(tile, 1);
        Assert.Equal([true, true, true], tile.Discs.Select(d => d.IsOn));
        t.App.Tap(tile, 0);
        Assert.Equal([false, true, true], tile.Discs.Select(d => d.IsOn));
    }

    [Fact]
    public async Task EditedColoursReachThePanelOfEveryLight()
    {
        await using var t = await ThreeAsync();
        t.App.OpenColours();
        t.App.EditColours!.Pick(new Rgb(1, 2, 3));
        t.App.CloseColours();
        var tile = t.Tile("g");
        t.App.Hold(tile);
        foreach (var part in tile.Parts)
        {
            part.Controls.ModeIndex = 0;
            Assert.Equal(t.App.Room.Swatches.Select(s => s.Colour), part.Controls.Swatches.Select(s => s.Colour));
        }
    }

    [Fact]
    public async Task ThePanelOpensOnTheWholeLight()
    {
        await using var t = await ThreeAsync();
        var tile = t.Tile("g");
        Assert.Equal(["All", "Left", "Light 2", "Light 3"], tile.Parts.Select(p => p.Name));
        t.App.Hold(tile);
        Assert.Same(tile.Parts[0], tile.Part);
        tile.Part = tile.Parts[2];
        t.App.CloseLight();
        t.App.Hold(tile);
        Assert.Same(tile.Parts[0], tile.Part);
    }

    [Fact]
    public async Task ChangingOnePartSendsToOnlyThatBulb()
    {
        await using var t = await ThreeAsync();
        var tile = t.Tile("g");
        t.App.Hold(tile);
        tile.Part = tile.Parts[2];
        tile.Part.Controls.Level = 80;
        await t.SettledAsync(1);
        await t.Ui.UntilAsync(() => t.Bulbs.Bulbs["b"].State is { IsOn: true, Brightness: 80 });
        Assert.Equal("b", Assert.Single(t.Bulbs.Sent).Id);
        Assert.Equal([true, true, true], tile.Discs.Select(d => d.IsOn));
    }

    [Fact]
    public async Task TheCountSaysLightsAndMoreThanThreeShowsAllAndTheNumber()
    {
        await using var three = await ThreeAsync();
        Assert.Equal("3 lights", three.Tile("g").CountText);
        await using var four = await WithGroupAsync(("a", Red, true), ("b", Green, true), ("c", Blue, true), ("d", Red, true));
        Assert.Equal(("4 lights", "All (4)"), (four.Tile("g").CountText, four.Tile("g").Parts[0].Name));
        await using var one = await TestApp.WithLightsAsync(1);
        var single = one.Tile("l00");
        Assert.Equal("", single.CountText);
        Assert.Single(single.Parts);
        Assert.Empty(single.Discs);
    }
}
