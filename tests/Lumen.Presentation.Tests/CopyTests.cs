using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Tests;

/// <summary>Dragging one light onto another.</summary>
public class CopyTests
{
    private static readonly Rgb Green = new(0, 255, 0);

    private static async Task<TestApp> TwoLightsAsync(bool isOn = true, int brightness = 30)
    {
        var t = new TestApp();
        t.Bulbs.Add("from", isOn, brightness, Green);
        t.Bulbs.Add("to", brightness: 90);
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("from", "From", ["from"]), new Light("to", "To", ["to"])] });
        return await t.StartAsync();
    }

    [Fact]
    public async Task TheSecondLightTakesTheColourAndBrightness()
    {
        await using var t = await TwoLightsAsync();
        t.App.Copy(t.Tile("from"), t.Tile("to"));

        Assert.Equal("30%", t.Tile("to").Status);
        await t.SettledAsync(1);
        var sent = t.Bulbs.Sent.Single();
        Assert.Equal("to", sent.Id);
        Assert.Equal(new LightChange { IsOn = true, Brightness = 30, Colour = (0, 255, 0) }, sent.Change);
    }

    [Fact]
    public async Task AWhiteIsCopiedAsAWhite()
    {
        await using var t = await TwoLightsAsync();
        t.Bulbs.Report(new BulbStatus("from", true, new LightState(true, 70, LightMode.White, 0, 0, 0, 25)));
        t.Ui.Run();

        t.App.Copy(t.Tile("from"), t.Tile("to"));

        await t.SettledAsync(1);
        Assert.Equal(new LightChange { IsOn = true, Brightness = 70, Warmth = 25 }, t.Bulbs.Sent.Single().Change);
    }

    [Fact]
    public async Task AnUnlitLightTurnsTheOtherOff()
    {
        await using var t = await TwoLightsAsync(isOn: false);
        t.App.Copy(t.Tile("from"), t.Tile("to"));

        await t.SettledAsync(1);
        Assert.Equal(new LightChange { IsOn = false }, t.Bulbs.Sent.Single().Change);
    }

    [Fact]
    public async Task OneUndoPutsTheSecondLightBack()
    {
        await using var t = await TwoLightsAsync();
        t.App.Copy(t.Tile("from"), t.Tile("to"));
        await t.Ui.UntilAsync(() => t.Bulbs.Bulbs["to"].State!.Brightness == 30);

        t.App.Undo();

        await t.Ui.UntilAsync(() => t.Bulbs.Bulbs["to"].State is { Brightness: 90, R: 255, G: 0 });
        Assert.False(t.App.CanUndo);
    }

    [Fact]
    public async Task EveryBulbInAGroupTakesTheLook()
    {
        var t = new TestApp();
        t.Bulbs.Add("from", brightness: 30, colour: Green);
        t.Bulbs.Add("a");
        t.Bulbs.Add("b", isOn: false);
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("from", "From", ["from"]), new Light("group", "Group", ["a", "b"])] });
        await using var _ = await t.StartAsync();

        t.App.Copy(t.Tile("from"), t.Tile("group"));

        await t.Ui.UntilAsync(() => new[] { "a", "b" }.All(id => t.Bulbs.Bulbs[id].State is { IsOn: true, Brightness: 30, G: 255 }));
    }

    [Fact]
    public async Task NothingIsCopiedOntoItselfOrWhileSelectingOrEditing()
    {
        await using var t = await TwoLightsAsync();
        var (from, to) = (t.Tile("from"), t.Tile("to"));
        t.App.Copy(from, from);
        t.App.ToggleSelecting();
        t.App.Copy(from, to);
        t.App.ToggleSelecting();
        t.App.StartEditing();
        t.App.Copy(from, to);

        Assert.False(t.App.CanUndo);
        Assert.Equal("90%", to.Status);
    }

    [Fact]
    public async Task ALightThatCannotBeReachedIsNeitherCopiedNorChanged()
    {
        var t = new TestApp();
        t.Bulbs.Add("here");
        t.Bulbs.Add("away", isReachable: false);
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("here", "Here", ["here"]), new Light("away", "Away", ["away"])] });
        await using var _ = await t.StartAsync();

        Assert.False(t.App.CanCopy(t.Tile("away"), t.Tile("here")));
        Assert.False(t.App.CanCopy(t.Tile("here"), t.Tile("away")));
    }
}
