using Lumen.Core;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Tests;

public class LightAppearanceTests
{
    private static readonly Rgb Red = new(255, 0, 0), Blue = new(0x2B, 0x55, 0xFF);

    private static LightAppearance Lit(int brightness, Rgb colour) => LightAppearance.From(true, true, brightness, colour);

    [Fact]
    public void OffAndUnreachableCarryNoColourOrBrightness()
    {
        Assert.Equal(LightAppearance.Off, LightAppearance.From(true, false, 80, Red));
        Assert.Equal(LightAppearance.Unreachable, LightAppearance.From(false, true, 80, Red));
        Assert.Equal(LightAppearance.Unreachable, LightAppearance.From(false, false, 0, default));
        Assert.False(LightAppearance.Off.HasDarkGlyph);
    }

    [Fact]
    public void TheDiscGetsStrongerWithBrightnessAndIsSolidAtFull()
    {
        var strengths = Enumerable.Range(1, 10).Select(step => Lit(step * 10, Red).Strength).ToList();
        Assert.Equal(strengths.Order(), strengths);
        Assert.Equal(10, strengths.Distinct().Count());
        Assert.Equal(1, strengths[^1], 6);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TheDimmestLightIsStillOnAndStillShowsItsColour(int brightness)
    {
        var dim = Lit(brightness, Blue);
        Assert.True(dim.IsOn);
        Assert.NotEqual(LightAppearance.Off, dim);
        Assert.Equal(Blue, dim.Colour);
        Assert.True(dim.Strength > LightAppearance.Faintest);
    }

    [Fact]
    public void EveryWhiteKeepsItsOwnTemperature()
    {
        var looks = Palette.Whites.Select(white => Lit(100, white)).ToList();
        Assert.Equal(Palette.Whites, looks.Select(l => l.Colour));
        Assert.All(looks, l => Assert.True(l.HasDarkGlyph));
    }

    [Fact]
    public void TheBulbIsDrawnInWhicheverOfBlackAndWhiteReadsBetter()
    {
        Assert.False(Lit(100, Blue).HasDarkGlyph);
        Assert.True(Lit(100, new Rgb(0xFF, 0x8A, 0x2A)).HasDarkGlyph);
        // Faint, the same orange is mostly the dark tile behind it.
        Assert.False(Lit(10, new Rgb(0xFF, 0x8A, 0x2A)).HasDarkGlyph);
    }

    [Fact]
    public void AVeryDarkColourIsLiftedSoItCanBeSeen()
    {
        Assert.Equal(new Rgb(153, 0, 0), Lit(100, new Rgb(20, 0, 0)).Colour);
        Assert.Equal(new Rgb(255, 255, 255), Lit(100, new Rgb(0, 0, 0)).Colour);
    }

    [Fact]
    public async Task TheTileFollowsTheSliderStepByStep()
    {
        await using var t = new TestApp();
        t.Bulbs.Add("a", brightness: 100);
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("l", "Lamp", ["a"])] });
        await t.StartAsync();
        var tile = t.Tile("l");
        var seen = new List<double>();
        tile.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TileViewModel.Icon)) seen.Add(tile.Icon.Strength);
        };

        foreach (var level in new[] { 70, 40, 10 }) tile.Controls.Level = level;

        Assert.Equal([Lit(70, Red).Strength, Lit(40, Red).Strength, Lit(10, Red).Strength], seen);
        tile.Controls.Level = 0;
        Assert.Equal(LightAppearance.Off, tile.Icon);
    }

    [Fact]
    public async Task ALightThatCannotBeReachedSaysSoEverywhereItsIconIsShown()
    {
        await using var t = new TestApp();
        t.Bulbs.Add("a", isReachable: false);
        t.Settings = new FakeSettings(new Settings { Lights = [new Light("l", "Lamp", ["a"])] });
        await t.StartAsync();
        var tile = t.Tile("l");
        Assert.Equal(LightAppearance.Unreachable, tile.Icon);
        Assert.Equal(LightAppearance.Unreachable, tile.Parts[0].Icon);
    }
}
