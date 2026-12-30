using Lumen.Core;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;
using Lumen.Presentation.Screens;

namespace Lumen.Presentation.Tests;

public class ColourTests
{
    private static readonly Rgb Pink = new(0xFF, 0x3D, 0x8F);
    private static readonly Rgb Sky = new(0x60, 0xCD, 0xFF);

    private static IEnumerable<Rgb> Room(TestApp t) => t.App.Room.Swatches.Select(s => s.Colour);

    private static async Task<(TestApp, EditColoursViewModel)> OpenAsync()
    {
        var t = await TestApp.WithLightsAsync(1);
        t.App.OpenColours();
        return (t, t.App.EditColours!);
    }

    [Fact]
    public async Task ReplacingASwatchUpdatesTheRoomAndTilesAndIsSaved()
    {
        var (t, edit) = await OpenAsync();
        await using var _ = t;
        edit.Replace(2, Pink);
        Assert.Equal(2, edit.Selected);
        Assert.Equal(Pink, edit.Current);
        Assert.Equal(Pink, Room(t).ElementAt(2));
        Assert.Equal(Pink, t.Tile("l00").Controls.Swatches[2].Colour);
        Assert.Equal("#FF3D8F", t.Settings.Saved.Colours[2]);
        Assert.Equal(5, t.Settings.Saved.Colours.Count);
        Assert.All(t.Settings.Saved.Colours, c => Assert.Matches("^#[0-9A-F]{6}$", c));
    }

    [Fact]
    public async Task PickingChangesTheSelectedSwatchAndUndoAndRedoFollow()
    {
        var (t, edit) = await OpenAsync();
        await using var _ = t;
        var was = edit.Colours;
        edit.Select(1);
        edit.Pick(Pink);
        edit.Pick(Sky);
        edit.Undo();
        Assert.Equal((Pink, true, true), (edit.Colours[1], edit.CanUndo, edit.CanRedo));
        edit.Undo();
        Assert.Equal(was, edit.Colours);
        Assert.Equal(was, Room(t));
        Assert.False(edit.CanUndo);
        edit.Redo(); edit.Redo();
        Assert.Equal(Sky, Room(t).ElementAt(1));
        Assert.Equal(Sky.Hex, t.Settings.Saved.Colours[1]);
        Assert.False(edit.CanRedo);
    }

    [Fact]
    public async Task OneWheelSlideIsOneUndoAndALaterOneIsAnother()
    {
        var (t, edit) = await OpenAsync();
        await using var _ = t;
        var was = edit.Current;
        foreach (var colour in new[] { new Rgb(1, 2, 3), new Rgb(4, 5, 6), Pink })
        {
            edit.Mix(colour);
            t.Time.Now += TimeSpan.FromMilliseconds(300);
        }
        t.Time.Now += TimeSpan.FromSeconds(2);
        edit.Mix(Sky);
        edit.Undo();
        Assert.Equal(Pink, edit.Current);
        edit.Undo();
        Assert.Equal(was, edit.Current);
        Assert.False(edit.CanUndo);
    }
}

public class MainColourTests
{
    private static byte[] Pixels(params (Rgb Colour, byte Alpha, int Count)[] runs) =>
        [.. runs.SelectMany(r => Enumerable.Range(0, r.Count).SelectMany(_ => new[] { r.Colour.B, r.Colour.G, r.Colour.R, r.Alpha }))];

    [Fact]
    public void TheTwoColoursThatFillTheMostAreUsed() =>
        Assert.Equal(new CoverColours(new(40, 40, 60), new(220, 20, 30)),
            MainColour.Of(Pixels((new Rgb(40, 40, 60), 255, 60), (new Rgb(220, 20, 30), 255, 30), (new Rgb(20, 220, 30), 255, 10))));

    [Fact]
    public void BrightColoursWinOnceTheyFillMoreThanFortyPercent() =>
        Assert.Equal(new CoverColours(new(220, 20, 30), new(20, 220, 30)),
            MainColour.Of(Pixels((new Rgb(40, 40, 60), 255, 58), (new Rgb(220, 20, 30), 255, 30), (new Rgb(20, 220, 30), 255, 12))));

    [Fact]
    public void ACoverWithOneColourHasItTwice() =>
        Assert.Equal(new CoverColours(new(90, 90, 90), new(90, 90, 90)), MainColour.Of(Pixels((new Rgb(90, 90, 90), 255, 20))));

    [Fact]
    public void DarkColoursStayDarkAndPaleOnesAreHeldBack()
    {
        Assert.Equal(new Rgb(84, 34, 54), MainColour.Shade(new Rgb(42, 17, 27), 0.95));
        Assert.True(MainColour.Shade(new Rgb(255, 255, 255), 0.95).R < 150);
    }

    [Fact]
    public void AFullyTransparentCoverHasNoColour()
    {
        Assert.Null(MainColour.Of(Pixels((new Rgb(220, 20, 30), 0, 16))));
        Assert.Null(MainColour.Of([]));
    }
}
