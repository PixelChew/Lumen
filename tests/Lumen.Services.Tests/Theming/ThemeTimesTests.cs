using Lumen.Core.Theming;
using Lumen.Services.Theming;

namespace Lumen.Services.Tests.Theming;

/// <summary>The times section, artwork layers, and the other keys added with them.</summary>
public sealed class ThemeTimesTests
{
    private const string FullTheme = """
        {
          "id": "test-day",
          "mode": "dark",
          "colours": {
            "accent": "#112233", "card": "#445566",
            "cardMode": "light", "cardText": "#010101", "cardTextQuiet": "#020202", "accentText": "#030303",
            "toolButton": "#040404", "toolButtonText": "#050505",
            "roomButtonOn": "#212121", "roomButtonOnText": "#222222", "roomButtonOff": "#232323", "roomButtonOffText": "#242424"
          },
          "typography": { "displayFontOnHeadings": true },
          "shapes": {
            "sliderHandleArtwork": [ { "path": "M10 50 L90 50", "stroke": "#060606", "strokeThickness": 4, "opacity": 0.5 } ],
            "sliderHandleFill": "#252525", "sliderHandleBorder": "#090909", "sliderHandleBorderThickness": 2
          },
          "lightIndicator": {
            "shape": "circle", "customPath": "M0 0 L1 1Z", "offFill": "#070707",
            "artwork": [ { "path": "M0 0 H100 V100 Z", "fill": "#111111" }, { "path": "M50 0 V100", "stroke": "#121212", "strokeThickness": 3 } ]
          },
          "layout": { "music": { "showPanel": true } },
          "background": { "kind": "image", "image": "assets/day.png", "stops": [ { "colour": "#111", "offset": 0 } ] },
          "weatherCard": {
            "style": "custom", "fill": "#0A0A0A", "border": "#0B0B0B", "borderThickness": 3, "innerLine": "#0C0C0C",
            "innerLineInset": 7, "divider": "#0D0D0D", "text": "#0E0E0E", "quietText": "#0F0F0F", "icon": "#101010",
            "sunIcon": "#111111", "valueBox": "#121212", "valueBoxRadius": 6, "valueText": "#131313"
          },
          "times": {
            "dawn": { "colours": { "accent": "#778899" } },
            "day": { "layout": { "music": { "showPanel": false } } },
            "sunset": { "background": { "image": "assets/sunset.png" } },
            "night": {
              "mode": "light",
              "colours": { "card": "#778899", "cardMode": "dark" },
              "typography": { "titleScale": 1.1 },
              "shapes": { "cardCornerRadius": 20, "sliderHandleArtwork": [] },
              "lightIndicator": { "offFill": "#080808", "customPath": "" },
              "layout": { "statusStrip": { "height": 60 } },
              "background": { "scrimColour": "#40000000", "stops": [] },
              "weatherCard": { "fill": "#1A1A1A" }
            }
          }
        }
        """;

    [Fact]
    public void NewKeys_AllParse()
    {
        var result = Resolve(FullTheme);
        Assert.Empty(result.Issues);

        var t = result.Theme;
        Assert.Equal(ThemeMode.Dark, t.Mode);
        Assert.Equal(ThemeMode.Light, t.Colours.CardMode);
        Assert.Equal(Grey(1), t.Colours.CardText);
        Assert.Equal(Grey(2), t.Colours.CardTextQuiet);
        Assert.Equal(Grey(3), t.Colours.AccentText);
        Assert.Equal(Grey(4), t.Colours.ToolButton);
        Assert.Equal(Grey(5), t.Colours.ToolButtonText);
        Assert.Equal(Grey(33), t.Colours.RoomButtonOn);
        Assert.Equal(Grey(34), t.Colours.RoomButtonOnText);
        Assert.Equal(Grey(35), t.Colours.RoomButtonOff);
        Assert.Equal(Grey(36), t.Colours.RoomButtonOffText);
        Assert.True(t.Typography.DisplayFontOnHeadings);
        Assert.Equal([new ArtworkLayer("M10 50 L90 50", null, Grey(6), 4, 0.5)], t.Shapes.SliderHandleArtwork!);
        Assert.Equal(Grey(37), t.Shapes.SliderHandleFill);
        Assert.Equal(Grey(9), t.Shapes.SliderHandleBorder);
        Assert.Equal(2, t.Shapes.SliderHandleBorderThickness);
        Assert.Equal(
            [
                new ArtworkLayer("M0 0 H100 V100 Z", Grey(17), null, 0, 1),
                new ArtworkLayer("M50 0 V100", null, Grey(18), 3, 1),
            ],
            t.LightIndicator.Artwork!);
        Assert.True(t.Layout.Music.ShowPanel);
        Assert.True(t.Layout.Music.AllowAlbumGlow);
        Assert.Equal(
            new WeatherCardTheme(
                WeatherCardStyleKind.Custom, Grey(10), Grey(11), 3, Grey(12), 7, Grey(13), Grey(14), Grey(15), Grey(16),
                Grey(17), Grey(18), 6, Grey(19)),
            t.WeatherCard);
    }

    [Fact]
    public void EachTime_ChangesOnlyWhatItNames()
    {
        var main = Resolve(FullTheme).Theme;
        var times = main.Times!;
        Assert.Equal(4, times.Count);
        Assert.All(times.Values, t => Assert.Null(t.Times));

        var bare = main with { Times = null };
        Assert.Equal(bare with { Colours = main.Colours with { Accent = Parse("#778899") } }, times[ThemeTime.Dawn]);
        Assert.Equal(
            bare with { Layout = main.Layout with { Music = main.Layout.Music with { ShowPanel = false } } },
            times[ThemeTime.Day]);
        Assert.Equal(
            bare with { Background = main.Background with { Image = "assets/sunset.png" } },
            times[ThemeTime.Sunset]);

        var night = times[ThemeTime.Night];
        Assert.Equal(ThemeMode.Light, night.Mode);
        Assert.Equal(main.Colours with { Card = Parse("#778899"), CardMode = ThemeMode.Dark }, night.Colours);
        Assert.Equal(main.Typography with { TitleScale = 1.1 }, night.Typography);
        Assert.Equal(main.Shapes with { CardCornerRadius = 20, SliderHandleArtwork = null }, night.Shapes);
        Assert.Equal(main.LightIndicator with { OffFill = Grey(8), CustomPath = null }, night.LightIndicator);
        Assert.Equal(main.Layout with { StatusStrip = main.Layout.StatusStrip with { Height = 60 } }, night.Layout);
        Assert.Equal("assets/day.png", night.Background.Image);
        Assert.Equal(BackgroundKind.Image, night.Background.Kind);
        Assert.Equal(Parse("#40000000"), night.Background.ScrimColour);
        Assert.Null(main.Background.ScrimColour);
        Assert.Equal(main.WeatherCard with { Fill = Grey(26) }, night.WeatherCard);
    }

    [Fact]
    public void Times_UnknownOrEmptyOnesAreSkipped()
    {
        var result = Resolve("""{ "id": "test-times", "times": { "noon": { "mode": "light" }, "dawn": {}, "Night": { "mode": "light" } } }""");

        Assert.Equal("times.noon", Assert.Single(result.Issues).Path);
        Assert.Equal([ThemeTime.Night], result.Theme.Times!.Keys);
    }

    [Fact]
    public void TimeImage_WinsOverInheritedTimeImages()
    {
        var theme = Resolve("""
            {
              "id": "test-images",
              "background": { "image": "main.png", "timeImages": { "dawn": "old-dawn.png", "night": "old-night.png" } },
              "times": {
                "dawn": { "colours": { "accent": "#111" } },
                "night": { "background": { "image": "night.png" } }
              }
            }
            """).Theme;

        foreach (var t in new[] { theme, Resolve(ThemeFileDto.Serialize(ThemeFileDto.FromResolved(theme))).Theme })
        {
            Assert.Equal("old-dawn.png", t.Times![ThemeTime.Dawn].Background.TimeImages["dawn"]);
            Assert.Equal("night.png", t.Times[ThemeTime.Night].Background.Image);
            Assert.False(t.Times[ThemeTime.Night].Background.TimeImages.ContainsKey("night"));
            Assert.Equal("old-night.png", t.Background.TimeImages["night"]);
        }
    }

    [Theory]
    [InlineData("colours", "cardMode")]
    [InlineData("colours", "cardText")]
    [InlineData("colours", "cardTextQuiet")]
    [InlineData("colours", "accentText")]
    [InlineData("colours", "toolButton")]
    [InlineData("colours", "toolButtonText")]
    [InlineData("colours", "roomButtonOn")]
    [InlineData("colours", "roomButtonOnText")]
    [InlineData("colours", "roomButtonOff")]
    [InlineData("colours", "roomButtonOffText")]
    [InlineData("shapes", "sliderHandleFill")]
    [InlineData("shapes", "sliderHandleBorder")]
    [InlineData("weatherCard", "style")]
    [InlineData("weatherCard", "fill")]
    [InlineData("weatherCard", "border")]
    [InlineData("weatherCard", "innerLine")]
    [InlineData("weatherCard", "divider")]
    [InlineData("weatherCard", "text")]
    [InlineData("weatherCard", "quietText")]
    [InlineData("weatherCard", "icon")]
    [InlineData("weatherCard", "sunIcon")]
    [InlineData("weatherCard", "valueBox")]
    [InlineData("weatherCard", "valueText")]
    public void BadValue_WarnsAndKeepsTheDefault(string section, string key)
    {
        var result = Resolve($$"""{ "id": "test-bad", "{{section}}": { "{{key}}": "nonsense" } }""");

        var issue = Assert.Single(result.Issues);
        Assert.Equal(ThemeIssueSeverity.Warning, issue.Severity);
        Assert.Equal($"{section}.{key}", issue.Path);
        Assert.Equal(BuiltInThemes.Default.Colours, result.Theme.Colours);
        Assert.Equal(BuiltInThemes.Default.Shapes, result.Theme.Shapes);
        Assert.Equal(BuiltInThemes.Default.WeatherCard, result.Theme.WeatherCard);
    }

    [Theory]
    [InlineData("""{ "fill": "#111" }""", "")]
    [InlineData("""{ "path": " ", "fill": "#111" }""", "")]
    [InlineData("""null""", "")]
    [InlineData("""{ "path": "M0 0 L1 1" }""", "")]
    [InlineData("""{ "path": "url(evil)", "fill": "#111" }""", ".path")]
    [InlineData("""{ "path": "M0 0 L1 1", "fill": "nope" }""", ".fill")]
    public void BadArtworkLayer_IsSkippedWithAWarning(string layer, string firstIssue)
    {
        const string Good = """{ "path": "M0 0 L9 9", "stroke": "#111111" }""";
        var result = Resolve($$"""
            {
              "id": "test-art",
              "lightIndicator": { "artwork": [ {{layer}}, {{Good}} ] },
              "shapes": { "sliderHandleArtwork": [ {{layer}} ] }
            }
            """);

        Assert.False(result.HasErrors);
        Assert.Contains(result.Issues, i => i.Path == "lightIndicator.artwork[0]" + firstIssue);
        Assert.Contains(result.Issues, i => i.Path == "lightIndicator.artwork[0]");
        Assert.Contains(result.Issues, i => i.Path == "shapes.sliderHandleArtwork[0]");
        Assert.DoesNotContain(result.Issues, i => i.Path.Contains("[1]", StringComparison.Ordinal));
        Assert.Equal([new ArtworkLayer("M0 0 L9 9", null, Grey(17), 0, 1)], result.Theme.LightIndicator.Artwork!);
        Assert.Null(result.Theme.Shapes.SliderHandleArtwork);
    }

    [Theory]
    [InlineData("borderThickness", 8)]
    [InlineData("innerLineInset", 16)]
    [InlineData("valueBoxRadius", 16)]
    public void WeatherCardNumbers_AreClamped(string key, double max)
    {
        foreach (var (raw, expected) in new[] { (-1.0, 0.0), (99.0, max) })
        {
            var result = Resolve($$"""{ "id": "test-card", "weatherCard": { "{{key}}": {{raw}} } }""");
            Assert.Equal($"weatherCard.{key}", Assert.Single(result.Issues).Path);
            var card = result.Theme.WeatherCard;
            Assert.Equal(expected, key switch
            {
                "borderThickness" => card.BorderThickness,
                "innerLineInset" => card.InnerLineInset,
                _ => card.ValueBoxRadius,
            });
        }
    }

    [Fact]
    public void Artwork_ClampsNumbersAndLimitsLayers()
    {
        var layers = string.Join(",", Enumerable.Repeat("""{ "path": "M0 0 L9 9", "stroke": "#111", "strokeThickness": 50, "opacity": -1 }""", 9));
        var result = Resolve($$"""
            { "id": "test-art", "shapes": { "sliderHandleBorderThickness": 9, "sliderHandleArtwork": [ {{layers}} ] } }
            """);

        Assert.Equal(6, result.Theme.Shapes.SliderHandleBorderThickness);
        Assert.Equal(ThemeResolver.MaxArtworkLayers, result.Theme.Shapes.SliderHandleArtwork!.Count);
        Assert.All(result.Theme.Shapes.SliderHandleArtwork, l => Assert.Equal((20.0, 0.0), (l.StrokeThickness, l.Opacity)));
        Assert.Contains(result.Issues, i => i.Path == "shapes.sliderHandleArtwork");
        Assert.Contains(result.Issues, i => i.Path == "shapes.sliderHandleBorderThickness");
    }

    [Fact]
    public void TimeArtwork_CanReplaceOrClearTheMainArtwork()
    {
        static string Theme(string layers) => $$"""
            {
              "id": "test-art",
              "lightIndicator": { "artwork": [ { "path": "M0 0 L9 9", "stroke": "#111111" } ] },
              "times": { "sunset": { "lightIndicator": { "artwork": [ {{layers}} ] } } }
            }
            """;

        var replaced = Resolve(Theme("""{ "path": "M1 1 L2 2", "fill": "#121212" }"""));
        Assert.Empty(replaced.Issues);
        Assert.Equal([new ArtworkLayer("M1 1 L2 2", Grey(18), null, 0, 1)], replaced.Theme.Times![ThemeTime.Sunset].LightIndicator.Artwork!);

        var cleared = Resolve(Theme(""));
        Assert.Empty(cleared.Issues);
        Assert.NotNull(cleared.Theme.LightIndicator.Artwork);
        Assert.Null(cleared.Theme.Times![ThemeTime.Sunset].LightIndicator.Artwork);

        var again = Resolve(ThemeFileDto.Serialize(ThemeFileDto.FromResolved(cleared.Theme)));
        Assert.NotNull(again.Theme.LightIndicator.Artwork);
        Assert.Null(again.Theme.Times![ThemeTime.Sunset].LightIndicator.Artwork);
    }

    [Fact]
    public void BadTimeValues_WarnWithTimePathsAndKeepMain()
    {
        var result = Resolve("""
            {
              "id": "test-bad-time",
              "colours": { "cardMode": "light", "card": "#445566" },
              "background": { "kind": "image", "image": "day.png" },
              "times": { "night": {
                "mode": "dusk",
                "colours": { "cardMode": "dusk", "card": "blue" },
                "lightIndicator": { "shape": "bat" },
                "background": { "image": "../night.png" },
                "weatherCard": { "sunIcon": "yellow" }
              } }
            }
            """);

        Assert.False(result.HasErrors);
        Assert.Equal(
            [
                "times.night.background.image", "times.night.colours.card", "times.night.colours.cardMode",
                "times.night.lightIndicator.shape", "times.night.mode", "times.night.weatherCard.sunIcon",
            ],
            result.Issues.Select(i => i.Path).Order(StringComparer.Ordinal));

        var night = result.Theme.Times![ThemeTime.Night];
        Assert.Equal(result.Theme.Mode, night.Mode);
        Assert.Equal(result.Theme.Colours, night.Colours);
        Assert.Equal(result.Theme.LightIndicator, night.LightIndicator);
        Assert.Equal("day.png", night.Background.Image);
        Assert.Equal(result.Theme.WeatherCard, night.WeatherCard);
    }

    [Fact]
    public void ForTime_PicksTheTimesTheThemeDefines()
    {
        var themed = new LoadedTheme(Resolve(FullTheme).Theme, "/themes/test-day", []);
        foreach (var time in Enum.GetValues<ThemeTime>())
        {
            var shown = themed.ForTime(time);
            Assert.Same(themed.Theme.Times![time], shown.Theme);
            Assert.Equal(themed.RootFolder, shown.RootFolder);
            Assert.Same(shown, shown.ForTime(time));
        }

        var nightOnly = new LoadedTheme(Resolve("""{ "id": "test-night", "times": { "night": { "mode": "light" } } }""").Theme, null, []);
        var plain = new LoadedTheme(BuiltInThemes.Default, null, []);
        foreach (var time in Enum.GetValues<ThemeTime>())
        {
            Assert.Equal(time != ThemeTime.Night, ReferenceEquals(nightOnly, nightOnly.ForTime(time)));
            Assert.Same(plain, plain.ForTime(time));
        }
    }

    [Fact]
    public void RoundTrip_KeepsNewKeysAndTimes()
    {
        var first = ThemeFileDto.FromResolved(Resolve(FullTheme).Theme);
        var json = ThemeFileDto.Serialize(first);
        var again = Resolve(json);

        Assert.Empty(again.Issues);
        Assert.Equal(json, ThemeFileDto.Serialize(ThemeFileDto.FromResolved(again.Theme)));

        var before = Resolve(FullTheme).Theme;
        Assert.Equal(before.Colours, again.Theme.Colours);
        // Records compare lists by reference, so the artwork is checked on its own.
        Assert.Equal(before.Shapes.SliderHandleArtwork!, again.Theme.Shapes.SliderHandleArtwork!);
        Assert.Equal(before.Shapes, again.Theme.Shapes with { SliderHandleArtwork = before.Shapes.SliderHandleArtwork });
        Assert.Equal(before.Typography, again.Theme.Typography);
        Assert.Equal(before.Layout, again.Theme.Layout);
        Assert.Equal(before.WeatherCard, again.Theme.WeatherCard);
        Assert.Equal(before.LightIndicator.Artwork!, again.Theme.LightIndicator.Artwork!);
        Assert.Equal(4, again.Theme.Times!.Count);

        var night = before.Times![ThemeTime.Night];
        var nightAgain = again.Theme.Times[ThemeTime.Night];
        Assert.Equal(night.Mode, nightAgain.Mode);
        Assert.Equal(night.Colours, nightAgain.Colours);
        Assert.Equal(night.Typography, nightAgain.Typography);
        Assert.Equal(night.Shapes, nightAgain.Shapes);
        Assert.Equal(night.LightIndicator.Artwork!, nightAgain.LightIndicator.Artwork!);
        Assert.Equal(night.LightIndicator, nightAgain.LightIndicator with { Artwork = night.LightIndicator.Artwork });
        Assert.Equal(night.Layout, nightAgain.Layout);
        Assert.Equal(night.WeatherCard, nightAgain.WeatherCard);
        Assert.Empty(nightAgain.Background.Stops);
        Assert.Equal("assets/day.png", nightAgain.Background.Image);
    }

    [Theory]
    [InlineData("""{ "id": "test-old" }""")]
    [InlineData("""{ "id": "test-old", "colours": {}, "typography": {}, "shapes": {}, "layout": { "music": {} }, "weatherCard": {}, "times": { "night": {} } }""")]
    public void FilesWithoutTheNewKeys_LookLikeDefault(string json)
    {
        var result = Resolve(json);
        var d = BuiltInThemes.Default;

        Assert.Empty(result.Issues);
        Assert.Null(result.Theme.Times);
        Assert.Equal(d.Colours, result.Theme.Colours);
        Assert.Equal(d.Typography, result.Theme.Typography);
        Assert.Equal(d.Shapes, result.Theme.Shapes);
        Assert.Equal(d.Layout, result.Theme.Layout);
        Assert.Equal(d.WeatherCard, result.Theme.WeatherCard);
    }

    [Fact]
    public void Default_UsesNoneOfTheNewOptions()
    {
        var d = BuiltInThemes.Default;
        Assert.Null(d.Times);
        Assert.Null(d.Colours.CardMode);
        Assert.Null(d.Colours.CardText);
        Assert.Null(d.Colours.CardTextQuiet);
        Assert.Null(d.Colours.AccentText);
        Assert.Null(d.Colours.ToolButton);
        Assert.Null(d.Colours.ToolButtonText);
        Assert.Null(d.Colours.RoomButtonOn);
        Assert.Null(d.Colours.RoomButtonOnText);
        Assert.Null(d.Colours.RoomButtonOff);
        Assert.Null(d.Colours.RoomButtonOffText);
        Assert.False(d.Typography.DisplayFontOnHeadings);
        Assert.Null(d.Shapes.SliderHandleArtwork);
        Assert.Null(d.Shapes.SliderHandleFill);
        Assert.Null(d.Shapes.SliderHandleBorder);
        Assert.Equal(0, d.Shapes.SliderHandleBorderThickness);
        Assert.Null(d.LightIndicator.Artwork);
        Assert.False(d.Layout.Music.ShowPanel);
        Assert.Equal(new WeatherCardTheme(WeatherCardStyleKind.Scene), d.WeatherCard);
    }

    private static ThemeValidationResult Resolve(string json) =>
        ThemeResolver.Resolve(ThemeFileDto.Deserialize(json)!.ToManifest());

    private static ThemeRgba Grey(byte v) => new(0xFF, v, v, v);

    private static ThemeRgba Parse(string hex)
    {
        Assert.True(ThemeColorParser.TryParse(hex, out var colour));
        return colour;
    }
}
