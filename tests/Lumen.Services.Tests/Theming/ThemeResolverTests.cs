using Lumen.Core.Theming;
using Lumen.Services.Theming;

namespace Lumen.Services.Tests.Theming;

public sealed class ThemeResolverTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lumen-theme-resolver-tests", Guid.NewGuid().ToString("N"));

    public ThemeResolverTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData("#abc", 255, 0xAA, 0xBB, 0xCC)]
    [InlineData("#8abc", 0x88, 0xAA, 0xBB, 0xCC)]
    [InlineData("#60cdff", 255, 0x60, 0xCD, 0xFF)]
    [InlineData("#17000000", 0x17, 0x00, 0x00, 0x00)]
    [InlineData("  #F4CB5B  ", 255, 0xF4, 0xCB, 0x5B)]
    public void ColorParser_ValidHexFormats_ParseCorrectly(string input, byte a, byte r, byte g, byte b)
    {
        Assert.True(ThemeColorParser.TryParse(input, out var parsed));
        Assert.Equal(new ThemeRgba(a, r, g, b), parsed);
        Assert.True(ThemeRgba.TryParse(input, out var viaStruct));
        Assert.Equal(parsed, viaStruct);
        Assert.Equal($"#{a:X2}{r:X2}{g:X2}{b:X2}", parsed.ToHex());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("60CDFF")]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#123456789")]
    [InlineData("#GGGGGG")]
    [InlineData("#+12345")]
    public void ColorParser_InvalidStrings_ReturnFalse(string? input)
    {
        Assert.False(ThemeColorParser.TryParse(input, out _));
    }

    [Fact]
    public void BuiltInDefault_MatchesApprovedLumenConstants()
    {
        var d = BuiltInThemes.Default;
        Assert.Equal("default", d.Id);
        Assert.True(d.IsBuiltIn);
        Assert.Equal("#FF60CDFF", d.Colours.Accent.ToHex());
        Assert.Equal("#FF3F3A52", d.Colours.WindowBackground.ToHex());
        Assert.Equal("#17000000", d.Colours.Card.ToHex());
        Assert.Equal("#48000000", d.Colours.CardOff.ToHex());
        Assert.Equal("#7C000000", d.Colours.CardProblem.ToHex());
        Assert.Equal("#0DFFFFFF", d.Colours.Row.ToHex());
        Assert.Equal("#12FFFFFF", d.Colours.CardStroke.ToHex());
        Assert.Equal(1.0, d.Colours.CardStrokeThickness);
        Assert.Equal("#FFFFFFFF", d.Colours.TextPrimary.ToHex());
        Assert.Equal("#CCFFFFFF", d.Colours.TextQuiet.ToHex());
        Assert.Equal("#FFF4CB5B", d.Colours.Warning.ToHex());
        Assert.Equal("#FFFF7B7B", d.Colours.Danger.ToHex());
        Assert.Equal("#FF6CCB5F", d.Colours.Positive.ToHex());
        Assert.Equal("#80FFFFFF", d.Colours.EditOutline.ToHex());
        Assert.Equal("#FF2A2A34", d.Colours.PanelBackground.ToHex());
        Assert.Equal("#40FFFFFF", d.Colours.PanelStroke.ToHex());
        Assert.Equal("#26FFFFFF", d.Colours.PanelDivider.ToHex());
        Assert.Equal("#FF21243C", d.Colours.ChipBackground.ToHex());
        Assert.Equal("#1AFFFFFF", d.Colours.SubtleFill.ToHex());
        Assert.Equal("#1FFFFFFF", d.Colours.ButtonFill.ToHex());
        Assert.Equal("#38FFFFFF", d.Colours.SliderTrack.ToHex());
        Assert.Equal("#18FFFFFF", d.Colours.SliderTrackDisabled.ToHex());
        Assert.Equal("#73000000", d.Colours.DimOverlay.ToHex());
        Assert.Equal("#33FFFFFF", d.Colours.Skeleton.ToHex());
        Assert.Equal(SurfaceMaterial.Acrylic, d.Colours.SidebarMaterial);
        Assert.Equal("#FF000000", d.Colours.SidebarTint.ToHex());
        Assert.Equal(0.1, d.Colours.SidebarTintOpacity);
        Assert.Equal(0.0, d.Colours.SidebarLuminosityOpacity);
        Assert.Equal("#FF80505A", d.Colours.SidebarFallback.ToHex());
        Assert.Null(d.Colours.SidebarGradientEnd);
        Assert.Equal(CardMaterial.Solid, d.Colours.CardMaterial);

        Assert.Equal("Segoe UI Variable Display", d.Typography.DisplayFont);
        Assert.Equal(ThemeFontWeight.SemiBold, d.Typography.TitleWeight);
        Assert.Equal(8.0, d.Shapes.CardCornerRadius);
        Assert.Equal(4.0, d.Shapes.RowCornerRadius);
        Assert.Equal(8.0, d.Shapes.ControlCornerRadius);
        Assert.Equal(16.0, d.Shapes.PillCornerRadius);
        Assert.Equal(6.0, d.Shapes.SmallCornerRadius);
        Assert.Equal(24.0, d.Shapes.SliderTrackThickness);
        Assert.Equal(40.0, d.Shapes.SliderThumbSize);
        Assert.Equal(12.0, d.Shapes.SliderCornerRadius);

        Assert.Equal(LightIndicatorShape.Circle, d.LightIndicator.Shape);
        Assert.Equal("\uEA80", d.LightIndicator.Glyph);
        Assert.Equal("#2EFFFFFF", d.LightIndicator.OffFill.ToHex());
        Assert.Equal("#80FFFFFF", d.LightIndicator.OffGlyph.ToHex());

        Assert.Equal(SidebarPosition.Left, d.Layout.Sidebar.Position);
        Assert.Equal(280.0, d.Layout.Sidebar.Width);
        Assert.Equal(112.0, d.Layout.Sidebar.BarHeight);
        Assert.Equal(32.0, d.Layout.Sidebar.Margin);
        Assert.Equal(48.0, d.Layout.StatusStrip.Height);
        Assert.Equal(NavigationMode.FlipHorizontal, d.Layout.Navigation.Mode);
        Assert.Equal(32.0, d.Layout.Home.ContentPadding);
        Assert.Equal(BackgroundKind.WeatherMesh, d.Background.Kind);
        Assert.Equal(WeatherCardStyleKind.Scene, d.WeatherCard.Style);
    }

    [Fact]
    public void BuiltInThemes_AllPassRoundTripWithZeroIssuesAndPlainCopy()
    {
        Assert.Equal(BuiltInThemes.DefaultId, Assert.Single(BuiltInThemes.All).Id);
        foreach (var theme in BuiltInThemes.All)
        {
            Assert.True(ThemeResolver.IsValidId(theme.Id));
            Assert.Same(theme, BuiltInThemes.Find(theme.Id.ToUpperInvariant()));
            Assert.DoesNotContain(";", theme.Description);
            Assert.DoesNotContain("\u2014", theme.Description);

            var summary = BuiltInThemes.Summarize(theme);
            Assert.DoesNotContain(";", summary.PreviewBadge);
            Assert.DoesNotContain("\u2014", summary.PreviewBadge);
            if (theme.Id == BuiltInThemes.DefaultId)
                Assert.Equal("Default", summary.PreviewBadge);

            var dto = ThemeFileDto.FromResolved(theme);
            var json = ThemeFileDto.Serialize(dto);
            var roundTripped = ThemeFileDto.Deserialize(json);
            Assert.NotNull(roundTripped);

            var result = ThemeResolver.Resolve(roundTripped!.ToManifest());
            Assert.False(result.HasErrors);
            Assert.Empty(result.Issues);
            Assert.Equal(theme.Colours, result.Theme.Colours);
            Assert.Equal(theme.Shapes, result.Theme.Shapes);
            Assert.Equal(theme.LightIndicator, result.Theme.LightIndicator);
            Assert.Equal(theme.Layout, result.Theme.Layout);
            Assert.Equal(theme.Background.Kind, result.Theme.Background.Kind);
            Assert.Equal(theme.WeatherCard, result.Theme.WeatherCard);
        }
    }

    [Fact]
    public void LightIndicatorModels_NeverExposeLitColourOverride()
    {
        foreach (var type in new[] { typeof(LightIndicatorStyle), typeof(LightIndicatorPatch), typeof(LightIndicatorDto) })
        {
            var names = type.GetProperties().Select(p => p.Name).ToArray();
            Assert.DoesNotContain(names, n => n.Contains("OnFill", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.Contains("LitColour", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.Contains("LitColor", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.Contains("BulbColour", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(names, n => n.Contains("Override", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Resolve_NullManifest_ReturnsErrorAndDefault()
    {
        var result = ThemeResolver.Resolve(null);
        Assert.True(result.HasErrors);
        Assert.Equal(BuiltInThemes.DefaultId, result.Theme.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Uppercase")]
    [InlineData("-leading-hyphen")]
    [InlineData("../escape")]
    [InlineData("a/b")]
    [InlineData("has space")]
    public void Resolve_InvalidId_ReturnsError(string? id)
    {
        var result = ThemeResolver.Resolve(new ThemeManifest { Id = id });
        Assert.True(result.HasErrors);
        Assert.Contains(result.Issues, i => i.Severity == ThemeIssueSeverity.Error && i.Path == "id");
    }

    [Fact]
    public void Resolve_SchemaVersion_ValidatesOldAndNewVersions()
    {
        var zero = ThemeResolver.Resolve(new ThemeManifest { Id = "test-a", SchemaVersion = 0 });
        Assert.True(zero.HasErrors);

        var newer = ThemeResolver.Resolve(new ThemeManifest { Id = "test-b", SchemaVersion = 2 });
        Assert.False(newer.HasErrors);
        Assert.Contains(newer.Issues, i =>
            i.Severity == ThemeIssueSeverity.Warning &&
            i.Path == "schemaVersion" &&
            i.Message.Contains("newer version of Lumen", StringComparison.Ordinal));
    }

    [Fact]
    public void Resolve_InheritsBaseThemeAndWarnsOnUnknownBase()
    {
        var fromDefault = ThemeResolver.Resolve(new ThemeManifest
        {
            Id = "my-look",
            Base = "default",
            Colours = new ThemeColoursPatch { Accent = "#00FFAA" },
        });
        Assert.False(fromDefault.HasErrors);
        Assert.Empty(fromDefault.Issues);
        Assert.Equal("#FF00FFAA", fromDefault.Theme.Colours.Accent.ToHex());
        Assert.Equal(BuiltInThemes.Default.Colours.WindowBackground, fromDefault.Theme.Colours.WindowBackground);
        Assert.Equal(BuiltInThemes.Default.Layout, fromDefault.Theme.Layout);

        var unknownBase = ThemeResolver.Resolve(new ThemeManifest
        {
            Id = "unknown-base",
            Base = "not-a-theme",
        });
        Assert.False(unknownBase.HasErrors);
        Assert.Contains(unknownBase.Issues, i => i.Severity == ThemeIssueSeverity.Warning && i.Path == "base");
        Assert.Equal(BuiltInThemes.Default.Colours.Accent, unknownBase.Theme.Colours.Accent);
    }

    [Fact]
    public void Resolve_BadColoursAndEnums_WarnAndKeepBase()
    {
        var result = ThemeResolver.Resolve(new ThemeManifest
        {
            Id = "bad-values",
            Mode = "999",
            Colours = new ThemeColoursPatch { Accent = "not-a-hex", SidebarMaterial = "glass" },
            LightIndicator = new LightIndicatorPatch { Shape = "rounded-square" },
            Layout = new ThemeLayoutPatch
            {
                Navigation = new NavigationLayoutPatch { Mode = "flip-vertical", PagerPosition = "top_center" },
            },
        });

        Assert.False(result.HasErrors);
        Assert.Equal(ThemeMode.Dark, result.Theme.Mode);
        Assert.Equal(BuiltInThemes.Default.Colours.Accent, result.Theme.Colours.Accent);
        Assert.Equal(SurfaceMaterial.Acrylic, result.Theme.Colours.SidebarMaterial);
        Assert.Equal(LightIndicatorShape.RoundedSquare, result.Theme.LightIndicator.Shape);
        Assert.Equal(NavigationMode.FlipHorizontal, result.Theme.Layout.Navigation.Mode);
        Assert.Equal(PagerPosition.TopCenter, result.Theme.Layout.Navigation.PagerPosition);

        foreach (var issue in result.Issues)
        {
            Assert.DoesNotContain(";", issue.Message);
            Assert.DoesNotContain("\u2014", issue.Message);
        }
    }

    [Fact]
    public void Resolve_OutOfRangeNumbersAndNonFinite_ClampWithWarnings()
    {
        var result = ThemeResolver.Resolve(new ThemeManifest
        {
            Id = "clamped-theme",
            Colours = new ThemeColoursPatch { CardStrokeThickness = 12, SidebarTintOpacity = -1, SidebarLuminosityOpacity = double.NaN },
            Typography = new ThemeTypographyPatch { TitleScale = 3, BodyScale = 0.2, LetterSpacing = 40 },
            Shapes = new ThemeShapesPatch
            {
                CardCornerRadius = 99,
                RowCornerRadius = 99,
                ControlCornerRadius = 99,
                PillCornerRadius = 99,
                SmallCornerRadius = 99,
                SliderTrackThickness = 100,
                SliderThumbSize = 5,
            },
            LightIndicator = new LightIndicatorPatch { GlyphScale = 5, GlowStrength = 2, BorderThickness = -1, CornerRadius = 50 },
            Layout = new ThemeLayoutPatch
            {
                Sidebar = new SidebarLayoutPatch { Width = 900, BarHeight = 10, Margin = 100 },
                StatusStrip = new StatusStripLayoutPatch { Height = 120 },
                Home = new HomeLayoutPatch { ContentPadding = -5 },
                Motion = new MotionSettingsPatch { Speed = 9 },
            },
            Background = new BackgroundPatch { Angle = 450, CenterX = 2, CenterY = -1, CycleSeconds = 1, ParticleCount = 99 },
        });

        Assert.False(result.HasErrors);
        Assert.Equal(6, result.Theme.Colours.CardStrokeThickness);
        Assert.Equal(0, result.Theme.Colours.SidebarTintOpacity);
        Assert.Equal(0.0, result.Theme.Colours.SidebarLuminosityOpacity);
        Assert.Equal(1.15, result.Theme.Typography.TitleScale);
        Assert.Equal(0.9, result.Theme.Typography.BodyScale);
        Assert.Equal(10, result.Theme.Typography.LetterSpacing);
        Assert.Equal(24, result.Theme.Shapes.CardCornerRadius);
        Assert.Equal(16, result.Theme.Shapes.RowCornerRadius);
        Assert.Equal(16, result.Theme.Shapes.ControlCornerRadius);
        Assert.Equal(24, result.Theme.Shapes.PillCornerRadius);
        Assert.Equal(12, result.Theme.Shapes.SmallCornerRadius);
        Assert.Equal(48, result.Theme.Shapes.SliderTrackThickness);
        Assert.Equal(20, result.Theme.Shapes.SliderThumbSize);
        Assert.Equal(1.6, result.Theme.LightIndicator.GlyphScale);
        Assert.Equal(1, result.Theme.LightIndicator.GlowStrength);
        Assert.Equal(0, result.Theme.LightIndicator.BorderThickness);
        Assert.Equal(32, result.Theme.LightIndicator.CornerRadius);
        Assert.Equal(320, result.Theme.Layout.Sidebar.Width);
        Assert.Equal(88, result.Theme.Layout.Sidebar.BarHeight);
        Assert.Equal(64, result.Theme.Layout.Sidebar.Margin);
        Assert.Equal(72, result.Theme.Layout.StatusStrip.Height);
        Assert.Equal(0, result.Theme.Layout.Home.ContentPadding);
        Assert.Equal(1.5, result.Theme.Layout.Motion.Speed);
        Assert.Equal(90, result.Theme.Background.Angle);
        Assert.Equal(1, result.Theme.Background.CenterX);
        Assert.Equal(0, result.Theme.Background.CenterY);
        Assert.Equal(4, result.Theme.Background.CycleSeconds);
        Assert.Equal(24, result.Theme.Background.ParticleCount);
        Assert.NotEmpty(result.Issues);

        var low = ThemeResolver.Resolve(new ThemeManifest
        {
            Id = "clamped-low",
            Typography = new ThemeTypographyPatch { TitleScale = 0.5, BodyScale = 1.5 },
            Layout = new ThemeLayoutPatch
            {
                Sidebar = new SidebarLayoutPatch { Width = 100, BarHeight = 200 },
            },
        });
        Assert.Equal(0.8, low.Theme.Typography.TitleScale);
        Assert.Equal(1.1, low.Theme.Typography.BodyScale);
        Assert.Equal(240, low.Theme.Layout.Sidebar.Width);
        Assert.Equal(128, low.Theme.Layout.Sidebar.BarHeight);
    }

    [Fact]
    public void Resolve_CollectionsAndPaths_AreBoundedAndSanitised()
    {
        var manifest = new ThemeManifest
        {
            Id = "collections-theme",
            Preview = "../escape.png",
            Typography = new ThemeTypographyPatch
            {
                DisplayFont = "fonts/custom.ttf#My Font",
                BodyFont = "../evil.ttf",
                MonoFont = "assets/font.exe",
            },
            LightIndicator = new LightIndicatorPatch
            {
                Glyph = "waytoolong",
                CustomPath = "M 0 0 L 10 10 Z",
                GlyphPath = "M 0 0; alert(1)",
            },
            Background = new BackgroundPatch
            {
                Image = "assets/bg.svg",
                TimeImages = new Dictionary<string, string>
                {
                    ["dawn"] = "assets/dawn.webp",
                    ["midnight"] = "assets/midnight.png",
                },
                Stops = Enumerable.Range(0, 10).Select(i => new GradientStopPatch("#FF0000", i / 9.0)).ToList(),
                MeshPools = ["#111111", "#222222"],
                WeatherPalettes = new Dictionary<string, IReadOnlyList<string>>
                {
                    ["night"] = ["#111111", "#222222", "#333333", "#444444", "#555555", "#666666", "#777777"],
                    ["bad"] = ["#111111"],
                },
                Orbs = Enumerable.Range(0, 7).Select(_ => new OrbPatch("#00FF00", 5000, 0.5, 0.5, 10, 10, 1, 2)).ToList(),
                Keyframes =
                [
                    ["#111111"],
                    ["#111111", "#222222", "#333333", "#444444", "#555555", "#666666", "#777777"],
                ],
            },
        };

        var result = ThemeResolver.Resolve(manifest);
        Assert.False(result.HasErrors);
        Assert.Null(result.Theme.Preview);
        Assert.Equal("fonts/custom.ttf#My Font", result.Theme.Typography.DisplayFont);
        Assert.Equal(BuiltInThemes.Default.Typography.BodyFont, result.Theme.Typography.BodyFont);
        Assert.Equal(BuiltInThemes.Default.Typography.MonoFont, result.Theme.Typography.MonoFont);
        Assert.Equal(BuiltInThemes.Default.LightIndicator.Glyph, result.Theme.LightIndicator.Glyph);
        Assert.Equal("M 0 0 L 10 10 Z", result.Theme.LightIndicator.CustomPath);
        Assert.Null(result.Theme.LightIndicator.GlyphPath);
        Assert.Null(result.Theme.Background.Image);
        Assert.Single(result.Theme.Background.TimeImages);
        Assert.Equal("assets/dawn.webp", result.Theme.Background.TimeImages["dawn"]);
        Assert.Equal(8, result.Theme.Background.Stops.Count);
        Assert.Empty(result.Theme.Background.MeshPools);
        Assert.Single(result.Theme.Background.WeatherPalettes);
        Assert.Equal(5, result.Theme.Background.Orbs.Count);
        Assert.All(result.Theme.Background.Orbs, o =>
        {
            Assert.Equal(2000, o.Size);
            Assert.Equal(4, o.Seconds);
            Assert.Equal(1, o.Opacity);
        });
        Assert.Single(result.Theme.Background.Keyframes);
        Assert.Equal(6, result.Theme.Background.Keyframes[0].Count);
    }

    [Fact]
    public void LoadedTheme_ResolveAssetPath_BlocksTraversalAndExternalSymlinks()
    {
        var assets = Path.Combine(_folder, "assets");
        Directory.CreateDirectory(assets);
        var inside = Path.Combine(assets, "bg.png");
        File.WriteAllText(inside, "png");

        var outside = Path.Combine(Path.GetDirectoryName(_folder)!, $"outside-{Guid.NewGuid():N}.png");
        File.WriteAllText(outside, "secret");
        try
        {
            var loaded = new LoadedTheme(BuiltInThemes.Default, _folder, []);
            Assert.Equal(Path.GetFullPath(inside), loaded.ResolveAssetPath("assets/bg.png"));
            Assert.Equal(Path.GetFullPath(inside), loaded.ResolveAssetPath(@"assets\bg.png"));
            Assert.Null(loaded.ResolveAssetPath("assets/missing.png"));
            Assert.Null(loaded.ResolveAssetPath("../outside.png"));
            Assert.Null(loaded.ResolveAssetPath(outside));
            Assert.Null(new LoadedTheme(BuiltInThemes.Default, null, []).ResolveAssetPath("assets/bg.png"));

            if (!OperatingSystem.IsWindows())
            {
                var linkPath = Path.Combine(assets, "link.png");
                File.CreateSymbolicLink(linkPath, outside);
                Assert.Null(loaded.ResolveAssetPath("assets/link.png"));
            }
        }
        finally
        {
            if (File.Exists(outside))
                File.Delete(outside);
        }
    }

    [Fact]
    public void ThemeFileDto_AllowsCommentsAndTrailingCommas()
    {
        var json = """
        {
          // comment line
          "id": "commented-theme",
          "name": "Commented",
          "colours": {
            "accent": "#FF00CC",
          },
        }
        """;

        var dto = ThemeFileDto.Deserialize(json);
        Assert.NotNull(dto);
        var result = ThemeResolver.Resolve(dto!.ToManifest());
        Assert.False(result.HasErrors);
        Assert.Equal("#FFFF00CC", result.Theme.Colours.Accent.ToHex());
    }
}
