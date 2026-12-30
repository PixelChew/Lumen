using System.Text.RegularExpressions;

namespace Lumen.Core.Theming;

/// <summary>
/// Resolves a raw <see cref="ThemeManifest"/> against a built-in base theme, validating and clamping every field without throwing.
/// </summary>
public static partial class ThemeResolver
{
    public const int MaxCustomPathLength = 2048;
    public const int MaxGradientStops = 8;
    public const int MaxOrbs = 5;
    public const int MaxKeyframes = 8;
    public const int MaxKeyframeColours = 6;
    public const int MeshPoolCount = 7;
    public const int MaxArtworkLayers = 8;

    public static IReadOnlySet<string> AllowedAssetExtensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".json", ".png", ".jpg", ".jpeg", ".webp", ".ttf", ".otf", ".svg",
    };

    public static IReadOnlySet<string> AllowedImageExtensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp",
    };

    public static IReadOnlySet<string> AllowedFontExtensions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".ttf", ".otf",
    };

    private static readonly HashSet<string> ValidTimeImageKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "dawn", "day", "sunset", "night",
    };

    [GeneratedRegex(@"^[a-z0-9][a-z0-9_-]{0,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex ThemeIdPattern();

    [GeneratedRegex(@"^[MmLlHhVvCcQqZz0-9\s,.\-+]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SafePathDataPattern();

    [GeneratedRegex(@"^[a-zA-Z0-9_-]{1,48}$", RegexOptions.CultureInvariant)]
    private static partial Regex PaletteKeyPattern();

    public static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && ThemeIdPattern().IsMatch(id);

    public static ThemeValidationResult Resolve(ThemeManifest? manifest)
    {
        var issues = new List<ThemeValidationIssue>();
        if (manifest is null)
        {
            issues.Add(new ThemeValidationIssue(ThemeIssueSeverity.Error, "theme", "The theme file was empty or could not be read"));
            return new ThemeValidationResult(BuiltInThemes.Default, issues);
        }

        // Schema version
        if (manifest.SchemaVersion is { } schemaVersion)
        {
            if (schemaVersion <= 0)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Error,
                    "schemaVersion",
                    "The theme schema version must be 1 or higher"));
            }
            else if (schemaVersion > ThemeSchema.CurrentVersion)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    "schemaVersion",
                    "This theme was made for a newer version of Lumen. Some settings may be ignored"));
            }
        }

        // Theme id
        var rawId = manifest.Id?.Trim();
        string id;
        if (IsValidId(rawId))
        {
            id = rawId!;
        }
        else
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Error,
                "id",
                "Theme id must be 1 to 48 lowercase letters, numbers, hyphens or underscores and start with a letter or number"));
            id = BuiltInThemes.DefaultId;
        }

        // Base theme
        ResolvedTheme baseTheme = BuiltInThemes.Default;
        string? baseId = BuiltInThemes.DefaultId;
        if (!string.IsNullOrWhiteSpace(manifest.Base))
        {
            var found = BuiltInThemes.Find(manifest.Base);
            if (found is not null)
            {
                baseTheme = found;
                baseId = found.Id;
            }
            else
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    "base",
                    $"Base theme '{manifest.Base.Trim()}' was not found. Using the default theme instead"));
            }
        }

        var name = CleanMetadata(manifest.Name, IsValidId(rawId) ? rawId! : baseTheme.Name, 80, "name", issues);
        var author = CleanMetadata(manifest.Author, "", 80, "author", issues);
        var version = CleanMetadata(manifest.Version, "1.0.0", 32, "version", issues);
        var description = CleanMetadata(manifest.Description, "", 300, "description", issues);
        var mode = ParseEnum(manifest.Mode, baseTheme.Mode, "mode", issues);
        var preview = ValidateAssetPath(manifest.Preview, AllowedImageExtensions, "preview", issues);

        var colours = ResolveColours(manifest.Colours, baseTheme.Colours, issues);
        var typography = ResolveTypography(manifest.Typography, baseTheme.Typography, issues);
        var shapes = ResolveShapes(manifest.Shapes, baseTheme.Shapes, issues);
        var indicator = ResolveIndicator(manifest.LightIndicator, baseTheme.LightIndicator, issues);
        var layout = ResolveLayout(manifest.Layout, baseTheme.Layout, issues);
        var background = ResolveBackground(manifest.Background, baseTheme.Background, issues);
        var weatherCard = ResolveWeatherCard(manifest.WeatherCard, baseTheme.WeatherCard, issues);

        var resolved = new ResolvedTheme(
            Id: id,
            Name: name,
            Author: author,
            Version: version,
            Description: description,
            BaseId: baseId,
            IsBuiltIn: false,
            Mode: mode,
            Colours: colours,
            Typography: typography,
            Shapes: shapes,
            LightIndicator: indicator,
            Layout: layout,
            Background: background,
            WeatherCard: weatherCard,
            Preview: preview);

        resolved = resolved with { Times = ResolveTimes(manifest.Times, resolved, issues) };

        return new ThemeValidationResult(resolved, issues);
    }

    /// <summary>Applies each time's section over the main values. Null when no time changes anything.</summary>
    private static IReadOnlyDictionary<ThemeTime, ResolvedTheme>? ResolveTimes(
        IReadOnlyDictionary<string, ThemeTimePatch>? patch,
        ResolvedTheme main,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return null;

        var result = new Dictionary<ThemeTime, ResolvedTheme>();
        foreach (var (key, section) in patch)
        {
            var cleanKey = key.Trim().ToLowerInvariant();
            ThemeTime? time = cleanKey switch
            {
                "dawn" => ThemeTime.Dawn,
                "day" => ThemeTime.Day,
                "sunset" => ThemeTime.Sunset,
                "night" => ThemeTime.Night,
                _ => null,
            };

            if (time is null)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    $"times.{cleanKey}",
                    $"Time '{cleanKey}' should be dawn, day, sunset or night and was skipped"));
                continue;
            }

            if (section is null or
                {
                    Mode: null, Colours: null, Typography: null, Shapes: null,
                    LightIndicator: null, Layout: null, Background: null, WeatherCard: null,
                })
            {
                continue;
            }

            var found = new List<ThemeValidationIssue>();
            result[time.Value] = main with
            {
                Mode = ParseEnum(section.Mode, main.Mode, "mode", found),
                Colours = ResolveColours(section.Colours, main.Colours, found),
                Typography = ResolveTypography(section.Typography, main.Typography, found),
                Shapes = ResolveShapes(section.Shapes, main.Shapes, found),
                LightIndicator = ResolveIndicator(section.LightIndicator, main.LightIndicator, found),
                Layout = ResolveLayout(section.Layout, main.Layout, found),
                Background = ResolveTimeBackground(section.Background, main.Background, cleanKey, found),
                WeatherCard = ResolveWeatherCard(section.WeatherCard, main.WeatherCard, found),
                Times = null,
            };

            foreach (var issue in found)
                issues.Add(issue with { Path = $"times.{cleanKey}.{issue.Path}" });
        }

        return result.Count == 0 ? null : result;
    }

    private static BackgroundDefinition ResolveTimeBackground(
        BackgroundPatch? patch,
        BackgroundDefinition main,
        string timeKey,
        List<ThemeValidationIssue> issues)
    {
        var background = ResolveBackground(patch, main, issues);

        // An image that cannot be used leaves the main image in place.
        if (background.Image is null)
            return background with { Image = main.Image };

        // An image named for this time wins over the main theme's timeImages.
        if (patch?.Image is null ||
            !background.TimeImages.ContainsKey(timeKey) ||
            patch.TimeImages?.Keys.Any(k => string.Equals(k.Trim(), timeKey, StringComparison.OrdinalIgnoreCase)) == true)
        {
            return background;
        }

        var timeImages = new Dictionary<string, string>(background.TimeImages, StringComparer.OrdinalIgnoreCase);
        timeImages.Remove(timeKey);
        return background with { TimeImages = timeImages };
    }

    private static ThemeColours ResolveColours(
        ThemeColoursPatch? patch,
        ThemeColours b,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return b;

        return b with
        {
            Accent = ParseColour(patch.Accent, b.Accent, "colours.accent", issues),
            WindowBackground = ParseColour(patch.WindowBackground, b.WindowBackground, "colours.windowBackground", issues),
            Card = ParseColour(patch.Card, b.Card, "colours.card", issues),
            CardOff = ParseColour(patch.CardOff, b.CardOff, "colours.cardOff", issues),
            CardProblem = ParseColour(patch.CardProblem, b.CardProblem, "colours.cardProblem", issues),
            Row = ParseColour(patch.Row, b.Row, "colours.row", issues),
            CardStroke = ParseColour(patch.CardStroke, b.CardStroke, "colours.cardStroke", issues),
            CardStrokeThickness = ClampDouble(patch.CardStrokeThickness, b.CardStrokeThickness, 0, 6, "colours.cardStrokeThickness", issues),
            TextPrimary = ParseColour(patch.TextPrimary, b.TextPrimary, "colours.textPrimary", issues),
            TextQuiet = ParseColour(patch.TextQuiet, b.TextQuiet, "colours.textQuiet", issues),
            Warning = ParseColour(patch.Warning, b.Warning, "colours.warning", issues),
            Danger = ParseColour(patch.Danger, b.Danger, "colours.danger", issues),
            Positive = ParseColour(patch.Positive, b.Positive, "colours.positive", issues),
            EditOutline = ParseColour(patch.EditOutline, b.EditOutline, "colours.editOutline", issues),
            PanelBackground = ParseColour(patch.PanelBackground, b.PanelBackground, "colours.panelBackground", issues),
            PanelStroke = ParseColour(patch.PanelStroke, b.PanelStroke, "colours.panelStroke", issues),
            PanelDivider = ParseColour(patch.PanelDivider, b.PanelDivider, "colours.panelDivider", issues),
            ChipBackground = ParseColour(patch.ChipBackground, b.ChipBackground, "colours.chipBackground", issues),
            SubtleFill = ParseColour(patch.SubtleFill, b.SubtleFill, "colours.subtleFill", issues),
            ButtonFill = ParseColour(patch.ButtonFill, b.ButtonFill, "colours.buttonFill", issues),
            SliderTrack = ParseColour(patch.SliderTrack, b.SliderTrack, "colours.sliderTrack", issues),
            SliderTrackDisabled = ParseColour(patch.SliderTrackDisabled, b.SliderTrackDisabled, "colours.sliderTrackDisabled", issues),
            DimOverlay = ParseColour(patch.DimOverlay, b.DimOverlay, "colours.dimOverlay", issues),
            Skeleton = ParseColour(patch.Skeleton, b.Skeleton, "colours.skeleton", issues),
            SidebarMaterial = ParseEnum(patch.SidebarMaterial, b.SidebarMaterial, "colours.sidebarMaterial", issues),
            SidebarTint = ParseColour(patch.SidebarTint, b.SidebarTint, "colours.sidebarTint", issues),
            SidebarTintOpacity = ClampDouble(patch.SidebarTintOpacity, b.SidebarTintOpacity, 0, 1, "colours.sidebarTintOpacity", issues),
            SidebarLuminosityOpacity = ClampDouble(patch.SidebarLuminosityOpacity, b.SidebarLuminosityOpacity, 0, 1, "colours.sidebarLuminosityOpacity", issues),
            SidebarFallback = ParseColour(patch.SidebarFallback, b.SidebarFallback, "colours.sidebarFallback", issues),
            SidebarGradientEnd = ParseNullableColour(patch.SidebarGradientEnd, b.SidebarGradientEnd, "colours.sidebarGradientEnd", issues),
            CardMaterial = ParseEnum(patch.CardMaterial, b.CardMaterial, "colours.cardMaterial", issues),
            CardMode = ParseNullableEnum(patch.CardMode, b.CardMode, "colours.cardMode", issues),
            CardText = ParseNullableColour(patch.CardText, b.CardText, "colours.cardText", issues),
            CardTextQuiet = ParseNullableColour(patch.CardTextQuiet, b.CardTextQuiet, "colours.cardTextQuiet", issues),
            AccentText = ParseNullableColour(patch.AccentText, b.AccentText, "colours.accentText", issues),
            ToolButton = ParseNullableColour(patch.ToolButton, b.ToolButton, "colours.toolButton", issues),
            ToolButtonText = ParseNullableColour(patch.ToolButtonText, b.ToolButtonText, "colours.toolButtonText", issues),
            RoomButtonOn = ParseNullableColour(patch.RoomButtonOn, b.RoomButtonOn, "colours.roomButtonOn", issues),
            RoomButtonOnText = ParseNullableColour(patch.RoomButtonOnText, b.RoomButtonOnText, "colours.roomButtonOnText", issues),
            RoomButtonOff = ParseNullableColour(patch.RoomButtonOff, b.RoomButtonOff, "colours.roomButtonOff", issues),
            RoomButtonOffText = ParseNullableColour(patch.RoomButtonOffText, b.RoomButtonOffText, "colours.roomButtonOffText", issues),
        };
    }

    private static ThemeTypography ResolveTypography(
        ThemeTypographyPatch? patch,
        ThemeTypography b,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return b;

        return b with
        {
            DisplayFont = ValidateFont(patch.DisplayFont, b.DisplayFont, "typography.displayFont", issues),
            BodyFont = ValidateFont(patch.BodyFont, b.BodyFont, "typography.bodyFont", issues),
            MonoFont = ValidateFont(patch.MonoFont, b.MonoFont, "typography.monoFont", issues),
            TitleScale = ClampDouble(patch.TitleScale, b.TitleScale, 0.8, 1.15, "typography.titleScale", issues),
            BodyScale = ClampDouble(patch.BodyScale, b.BodyScale, 0.9, 1.1, "typography.bodyScale", issues),
            TitleWeight = ParseEnum(patch.TitleWeight, b.TitleWeight, "typography.titleWeight", issues),
            LetterSpacing = ClampDouble(patch.LetterSpacing, b.LetterSpacing, -2, 10, "typography.letterSpacing", issues),
            DisplayFontOnHeadings = patch.DisplayFontOnHeadings ?? b.DisplayFontOnHeadings,
        };
    }

    private static ThemeShapes ResolveShapes(
        ThemeShapesPatch? patch,
        ThemeShapes b,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return b;

        return b with
        {
            CardCornerRadius = ClampDouble(patch.CardCornerRadius, b.CardCornerRadius, 0, 24, "shapes.cardCornerRadius", issues),
            RowCornerRadius = ClampDouble(patch.RowCornerRadius, b.RowCornerRadius, 0, 16, "shapes.rowCornerRadius", issues),
            ControlCornerRadius = ClampDouble(patch.ControlCornerRadius, b.ControlCornerRadius, 0, 16, "shapes.controlCornerRadius", issues),
            PillCornerRadius = ClampDouble(patch.PillCornerRadius, b.PillCornerRadius, 0, 24, "shapes.pillCornerRadius", issues),
            SmallCornerRadius = ClampDouble(patch.SmallCornerRadius, b.SmallCornerRadius, 0, 12, "shapes.smallCornerRadius", issues),
            SliderTrackThickness = ClampDouble(patch.SliderTrackThickness, b.SliderTrackThickness, 8, 48, "shapes.sliderTrackThickness", issues),
            SliderThumbSize = ClampDouble(patch.SliderThumbSize, b.SliderThumbSize, 20, 64, "shapes.sliderThumbSize", issues),
            SliderCornerRadius = ClampDouble(patch.SliderCornerRadius, b.SliderCornerRadius, 0, 32, "shapes.sliderCornerRadius", issues),
            SliderHandleArtwork = ResolveArtwork(patch.SliderHandleArtwork, b.SliderHandleArtwork, "shapes.sliderHandleArtwork", issues),
            SliderHandleFill = ParseNullableColour(patch.SliderHandleFill, b.SliderHandleFill, "shapes.sliderHandleFill", issues),
            SliderHandleBorder = ParseNullableColour(patch.SliderHandleBorder, b.SliderHandleBorder, "shapes.sliderHandleBorder", issues),
            SliderHandleBorderThickness = ClampDouble(patch.SliderHandleBorderThickness, b.SliderHandleBorderThickness, 0, 6, "shapes.sliderHandleBorderThickness", issues),
        };
    }

    private static LightIndicatorStyle ResolveIndicator(
        LightIndicatorPatch? patch,
        LightIndicatorStyle b,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return b;

        var glyph = b.Glyph;
        if (patch.Glyph is not null)
        {
            var trimmed = patch.Glyph.Trim();
            if (trimmed.Length is >= 1 and <= 4)
            {
                glyph = trimmed;
            }
            else
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    "lightIndicator.glyph",
                    "Indicator glyph must be 1 to 4 characters. Keeping the default icon"));
            }
        }

        return b with
        {
            Shape = ParseEnum(patch.Shape, b.Shape, "lightIndicator.shape", issues),
            CornerRadius = ClampNullableDouble(patch.CornerRadius, b.CornerRadius, 0, 32, "lightIndicator.cornerRadius", issues),
            CustomPath = ValidatePathData(patch.CustomPath, b.CustomPath, "lightIndicator.customPath", issues),
            Glyph = glyph,
            GlyphPath = ValidatePathData(patch.GlyphPath, b.GlyphPath, "lightIndicator.glyphPath", issues),
            GlyphScale = ClampDouble(patch.GlyphScale, b.GlyphScale, 0.5, 1.6, "lightIndicator.glyphScale", issues),
            OffFill = ParseColour(patch.OffFill, b.OffFill, "lightIndicator.offFill", issues),
            OffGlyph = ParseColour(patch.OffGlyph, b.OffGlyph, "lightIndicator.offGlyph", issues),
            GlowStrength = ClampDouble(patch.GlowStrength, b.GlowStrength, 0, 1, "lightIndicator.glowStrength", issues),
            BorderThickness = ClampDouble(patch.BorderThickness, b.BorderThickness, 0, 6, "lightIndicator.borderThickness", issues),
            BorderColour = ParseNullableColour(patch.BorderColour, b.BorderColour, "lightIndicator.borderColour", issues),
            BorderUsesLightColour = patch.BorderUsesLightColour ?? b.BorderUsesLightColour,
            Artwork = ResolveArtwork(patch.Artwork, b.Artwork, "lightIndicator.artwork", issues),
        };
    }

    private static ThemeLayout ResolveLayout(
        ThemeLayoutPatch? patch,
        ThemeLayout b,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return b;

        var sidebar = patch.Sidebar is null
            ? b.Sidebar
            : b.Sidebar with
            {
                Position = ParseEnum(patch.Sidebar.Position, b.Sidebar.Position, "layout.sidebar.position", issues),
                Width = ClampDouble(patch.Sidebar.Width, b.Sidebar.Width, 240, 320, "layout.sidebar.width", issues),
                BarHeight = ClampDouble(patch.Sidebar.BarHeight, b.Sidebar.BarHeight, 88, 128, "layout.sidebar.barHeight", issues),
                Margin = ClampDouble(patch.Sidebar.Margin, b.Sidebar.Margin, 0, 64, "layout.sidebar.margin", issues),
                Scope = ParseEnum(patch.Sidebar.Scope, b.Sidebar.Scope, "layout.sidebar.scope", issues),
            };

        var statusStrip = patch.StatusStrip is null
            ? b.StatusStrip
            : b.StatusStrip with
            {
                Position = ParseEnum(patch.StatusStrip.Position, b.StatusStrip.Position, "layout.statusStrip.position", issues),
                Height = ClampDouble(patch.StatusStrip.Height, b.StatusStrip.Height, 32, 72, "layout.statusStrip.height", issues),
                ShowBrand = patch.StatusStrip.ShowBrand ?? b.StatusStrip.ShowBrand,
            };

        var navigation = patch.Navigation is null
            ? b.Navigation
            : b.Navigation with
            {
                Mode = ParseEnum(patch.Navigation.Mode, b.Navigation.Mode, "layout.navigation.mode", issues),
                PagerPosition = ParseEnum(patch.Navigation.PagerPosition, b.Navigation.PagerPosition, "layout.navigation.pagerPosition", issues),
                ShowPagerArrows = patch.Navigation.ShowPagerArrows ?? b.Navigation.ShowPagerArrows,
            };

        var home = patch.Home is null
            ? b.Home
            : b.Home with
            {
                HeaderVisible = patch.Home.HeaderVisible ?? b.Home.HeaderVisible,
                GreetingAlignment = ParseEnum(patch.Home.GreetingAlignment, b.Home.GreetingAlignment, "layout.home.greetingAlignment", issues),
                ContentPadding = ClampDouble(patch.Home.ContentPadding, b.Home.ContentPadding, 0, 64, "layout.home.contentPadding", issues),
            };

        var music = patch.Music is null
            ? b.Music
            : b.Music with
            {
                AllowAlbumGlow = patch.Music.AllowAlbumGlow ?? b.Music.AllowAlbumGlow,
                ShowPanel = patch.Music.ShowPanel ?? b.Music.ShowPanel,
            };

        var motion = patch.Motion is null
            ? b.Motion
            : b.Motion with
            {
                PageTransition = ParseEnum(patch.Motion.PageTransition, b.Motion.PageTransition, "layout.motion.pageTransition", issues),
                Speed = ClampDouble(patch.Motion.Speed, b.Motion.Speed, 0, 1.5, "layout.motion.speed", issues),
                EnablePanelSlides = patch.Motion.EnablePanelSlides ?? b.Motion.EnablePanelSlides,
            };

        return new ThemeLayout(sidebar, statusStrip, navigation, home, music, motion);
    }

    private static BackgroundDefinition ResolveBackground(
        BackgroundPatch? patch,
        BackgroundDefinition b,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return b;

        var angle = NormalizeAngle(patch.Angle, b.Angle, "background.angle", issues);
        var stops = ResolveStops(patch.Stops, b.Stops, issues);
        var meshPools = ResolveMeshPools(patch.MeshPools, b.MeshPools, "background.meshPools", issues);
        var weatherPalettes = ResolveWeatherPalettes(patch.WeatherPalettes, b.WeatherPalettes, issues);
        var image = patch.Image is null ? b.Image : ValidateAssetPath(patch.Image, AllowedImageExtensions, "background.image", issues);
        var timeImages = ResolveTimeImages(patch.TimeImages, b.TimeImages, issues);
        var orbs = ResolveOrbs(patch.Orbs, b.Orbs, issues);
        var keyframes = ResolveKeyframes(patch.Keyframes, b.Keyframes, issues);

        return b with
        {
            Kind = ParseEnum(patch.Kind, b.Kind, "background.kind", issues),
            Colour = ParseColour(patch.Colour, b.Colour, "background.colour", issues),
            Angle = angle,
            CenterX = ClampDouble(patch.CenterX, b.CenterX, 0, 1, "background.centerX", issues),
            CenterY = ClampDouble(patch.CenterY, b.CenterY, 0, 1, "background.centerY", issues),
            Stops = stops,
            MeshPools = meshPools,
            WeatherPalettes = weatherPalettes,
            Image = image,
            TimeImages = timeImages,
            ImageStretch = ParseEnum(patch.ImageStretch, b.ImageStretch, "background.imageStretch", issues),
            Orbs = orbs,
            Keyframes = keyframes,
            CycleSeconds = ClampDouble(patch.CycleSeconds, b.CycleSeconds, 4, 120, "background.cycleSeconds", issues),
            ParticleCount = ClampInt(patch.ParticleCount, b.ParticleCount, 4, 24, "background.particleCount", issues),
            ParticleColour = ParseColour(patch.ParticleColour, b.ParticleColour, "background.particleColour", issues),
            ScrimColour = ParseNullableColour(patch.ScrimColour, b.ScrimColour, "background.scrimColour", issues),
            FollowsWeather = patch.FollowsWeather ?? b.FollowsWeather,
        };
    }

    private static WeatherCardTheme ResolveWeatherCard(
        WeatherCardPatch? patch,
        WeatherCardTheme b,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return b;

        return b with
        {
            Style = ParseEnum(patch.Style, b.Style, "weatherCard.style", issues),
            Fill = ParseNullableColour(patch.Fill, b.Fill, "weatherCard.fill", issues),
            Border = ParseNullableColour(patch.Border, b.Border, "weatherCard.border", issues),
            BorderThickness = ClampDouble(patch.BorderThickness, b.BorderThickness, 0, 8, "weatherCard.borderThickness", issues),
            InnerLine = ParseNullableColour(patch.InnerLine, b.InnerLine, "weatherCard.innerLine", issues),
            InnerLineInset = ClampDouble(patch.InnerLineInset, b.InnerLineInset, 0, 16, "weatherCard.innerLineInset", issues),
            Divider = ParseNullableColour(patch.Divider, b.Divider, "weatherCard.divider", issues),
            Text = ParseNullableColour(patch.Text, b.Text, "weatherCard.text", issues),
            QuietText = ParseNullableColour(patch.QuietText, b.QuietText, "weatherCard.quietText", issues),
            Icon = ParseNullableColour(patch.Icon, b.Icon, "weatherCard.icon", issues),
            SunIcon = ParseNullableColour(patch.SunIcon, b.SunIcon, "weatherCard.sunIcon", issues),
            ValueBox = ParseNullableColour(patch.ValueBox, b.ValueBox, "weatherCard.valueBox", issues),
            ValueBoxRadius = ClampDouble(patch.ValueBoxRadius, b.ValueBoxRadius, 0, 16, "weatherCard.valueBoxRadius", issues),
            ValueText = ParseNullableColour(patch.ValueText, b.ValueText, "weatherCard.valueText", issues),
        };
    }

    /// <summary>Null when there is nothing to draw. An empty list clears what the base theme had.</summary>
    private static IReadOnlyList<ArtworkLayer>? ResolveArtwork(
        IReadOnlyList<ArtworkLayerPatch>? patch,
        IReadOnlyList<ArtworkLayer>? fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return fallback;

        if (patch.Count > MaxArtworkLayers)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                $"Artwork supports up to {MaxArtworkLayers} layers. Extra layers were ignored"));
        }

        var count = Math.Min(patch.Count, MaxArtworkLayers);
        var result = new List<ArtworkLayer>(count);
        for (var i = 0; i < count; i++)
        {
            var layer = patch[i];
            var layerPath = $"{path}[{i}]";
            var data = ValidatePathData(layer?.Path, null, $"{layerPath}.path", issues);
            if (layer is null || data is null)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    layerPath,
                    "Artwork layer has no usable path and was skipped"));
                continue;
            }

            var fill = ParseNullableColour(layer.Fill, null, $"{layerPath}.fill", issues);
            var stroke = ParseNullableColour(layer.Stroke, null, $"{layerPath}.stroke", issues);
            if (fill is null && stroke is null)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    layerPath,
                    "Artwork layer needs a fill or a stroke and was skipped"));
                continue;
            }

            result.Add(new ArtworkLayer(
                data,
                fill,
                stroke,
                ClampDouble(layer.StrokeThickness, 0, 0, 20, $"{layerPath}.strokeThickness", issues),
                ClampDouble(layer.Opacity, 1, 0, 1, $"{layerPath}.opacity", issues)));
        }

        return result.Count == 0 ? null : result;
    }

    private static IReadOnlyList<GradientStopSpec> ResolveStops(
        IReadOnlyList<GradientStopPatch>? patch,
        IReadOnlyList<GradientStopSpec> fallback,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return fallback;

        if (patch.Count > MaxGradientStops)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                "background.stops",
                $"Background gradients support up to {MaxGradientStops} stops. Extra stops were ignored"));
        }

        var count = Math.Min(patch.Count, MaxGradientStops);
        var result = new List<GradientStopSpec>(count);
        for (var i = 0; i < count; i++)
        {
            var stop = patch[i];
            var path = $"background.stops[{i}]";
            if (stop is null || !ThemeColorParser.TryParse(stop.Colour, out var colour))
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    $"{path}.colour",
                    "Gradient stop colour could not be read and was skipped"));
                continue;
            }

            var defaultOffset = count == 1 ? 0.0 : (double)i / (count - 1);
            var offset = ClampDouble(stop.Offset, defaultOffset, 0, 1, $"{path}.offset", issues);
            result.Add(new GradientStopSpec(colour, offset));
        }

        return result;
    }

    private static IReadOnlyList<ThemeRgba> ResolveMeshPools(
        IReadOnlyList<string>? patch,
        IReadOnlyList<ThemeRgba> fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return fallback;

        if (patch.Count != MeshPoolCount)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                $"Mesh colours need exactly {MeshPoolCount} values. Keeping the previous palette"));
            return fallback;
        }

        var parsed = new ThemeRgba[MeshPoolCount];
        for (var i = 0; i < MeshPoolCount; i++)
        {
            if (!ThemeColorParser.TryParse(patch[i], out parsed[i]))
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    $"{path}[{i}]",
                    "Mesh colour could not be read. Keeping the previous palette"));
                return fallback;
            }
        }

        return parsed;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<ThemeRgba>> ResolveWeatherPalettes(
        IReadOnlyDictionary<string, IReadOnlyList<string>>? patch,
        IReadOnlyDictionary<string, IReadOnlyList<ThemeRgba>> fallback,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return fallback;

        var result = new Dictionary<string, IReadOnlyList<ThemeRgba>>(fallback, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, values) in patch)
        {
            var cleanKey = key?.Trim() ?? "";
            var entryPath = $"background.weatherPalettes.{cleanKey}";
            if (!PaletteKeyPattern().IsMatch(cleanKey))
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    entryPath,
                    "Weather palette name is not valid and was skipped"));
                continue;
            }

            if (values is null || values.Count != MeshPoolCount)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    entryPath,
                    $"Weather palette '{cleanKey}' needs exactly {MeshPoolCount} colours and was skipped"));
                continue;
            }

            var parsed = new ThemeRgba[MeshPoolCount];
            var valid = true;
            for (var i = 0; i < MeshPoolCount; i++)
            {
                if (!ThemeColorParser.TryParse(values[i], out parsed[i]))
                {
                    issues.Add(new ThemeValidationIssue(
                        ThemeIssueSeverity.Warning,
                        $"{entryPath}[{i}]",
                        $"Weather palette '{cleanKey}' had a colour that could not be read and was skipped"));
                    valid = false;
                    break;
                }
            }

            if (valid)
                result[cleanKey] = parsed;
        }

        return result;
    }

    private static IReadOnlyDictionary<string, string> ResolveTimeImages(
        IReadOnlyDictionary<string, string>? patch,
        IReadOnlyDictionary<string, string> fallback,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return fallback;

        var result = new Dictionary<string, string>(fallback, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in patch)
        {
            var cleanKey = key?.Trim() ?? "";
            var entryPath = $"background.timeImages.{cleanKey}";
            if (!ValidTimeImageKeys.Contains(cleanKey))
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    entryPath,
                    $"Time image key '{cleanKey}' should be dawn, day, sunset or night and was skipped"));
                continue;
            }

            var safe = ValidateAssetPath(value, AllowedImageExtensions, entryPath, issues);
            if (safe is not null)
                result[cleanKey.ToLowerInvariant()] = safe;
        }

        return result;
    }

    private static IReadOnlyList<OrbSpec> ResolveOrbs(
        IReadOnlyList<OrbPatch>? patch,
        IReadOnlyList<OrbSpec> fallback,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return fallback;

        if (patch.Count > MaxOrbs)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                "background.orbs",
                $"Animated orbs support up to {MaxOrbs} orbs. Extra orbs were ignored"));
        }

        var count = Math.Min(patch.Count, MaxOrbs);
        var result = new List<OrbSpec>(count);
        for (var i = 0; i < count; i++)
        {
            var orb = patch[i];
            var path = $"background.orbs[{i}]";
            if (orb is null || !ThemeColorParser.TryParse(orb.Colour, out var colour))
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    $"{path}.colour",
                    "Orb colour could not be read and that orb was skipped"));
                continue;
            }

            var size = ClampDouble(orb.Size, 800, 50, 2000, $"{path}.size", issues);
            var x = FiniteDouble(orb.X, 0.5, $"{path}.x", issues);
            var y = FiniteDouble(orb.Y, 0.5, $"{path}.y", issues);
            var moveX = FiniteDouble(orb.MoveX, 160, $"{path}.moveX", issues);
            var moveY = FiniteDouble(orb.MoveY, 120, $"{path}.moveY", issues);
            var seconds = ClampDouble(orb.Seconds, 32, 4, 120, $"{path}.seconds", issues);
            var opacity = ClampDouble(orb.Opacity, 0.5, 0, 1, $"{path}.opacity", issues);
            result.Add(new OrbSpec(colour, size, x, y, moveX, moveY, seconds, opacity));
        }

        return result;
    }

    private static IReadOnlyList<IReadOnlyList<ThemeRgba>> ResolveKeyframes(
        IReadOnlyList<IReadOnlyList<string>>? patch,
        IReadOnlyList<IReadOnlyList<ThemeRgba>> fallback,
        List<ThemeValidationIssue> issues)
    {
        if (patch is null)
            return fallback;

        if (patch.Count > MaxKeyframes)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                "background.keyframes",
                $"Animated backgrounds support up to {MaxKeyframes} keyframes. Extra keyframes were ignored"));
        }

        var count = Math.Min(patch.Count, MaxKeyframes);
        var frames = new List<IReadOnlyList<ThemeRgba>>(count);
        for (var i = 0; i < count; i++)
        {
            var rawFrame = patch[i];
            var framePath = $"background.keyframes[{i}]";
            if (rawFrame is null)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    framePath,
                    "Keyframe was empty and skipped"));
                continue;
            }

            if (rawFrame.Count > MaxKeyframeColours)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    framePath,
                    $"Each keyframe supports up to {MaxKeyframeColours} colours. Extra colours were ignored"));
            }

            var colourCount = Math.Min(rawFrame.Count, MaxKeyframeColours);
            var parsed = new List<ThemeRgba>(colourCount);
            for (var c = 0; c < colourCount; c++)
            {
                if (ThemeColorParser.TryParse(rawFrame[c], out var rgba))
                {
                    parsed.Add(rgba);
                }
                else
                {
                    issues.Add(new ThemeValidationIssue(
                        ThemeIssueSeverity.Warning,
                        $"{framePath}[{c}]",
                        "Keyframe colour could not be read and was skipped"));
                }
            }

            if (parsed.Count < 2)
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    framePath,
                    "Each keyframe needs at least 2 valid colours and was skipped"));
                continue;
            }

            frames.Add(parsed);
        }

        return frames;
    }

    private static string CleanMetadata(
        string? raw,
        string fallback,
        int maxLength,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return fallback;

        var trimmed = raw.Trim();
        if (trimmed.Length > maxLength)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                $"Text was longer than {maxLength} characters and was shortened"));
            return trimmed[..maxLength];
        }

        return trimmed;
    }

    private static string ValidateFont(
        string? raw,
        string fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
            return fallback;

        var hashIndex = trimmed.IndexOf('#');
        var filePart = hashIndex >= 0 ? trimmed[..hashIndex] : trimmed;
        var familyPart = hashIndex >= 0 ? trimmed[(hashIndex + 1)..] : null;
        var looksLikeAsset = filePart.Contains('/') || filePart.Contains('\\') ||
            filePart.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
            filePart.EndsWith(".otf", StringComparison.OrdinalIgnoreCase);

        if (looksLikeAsset)
        {
            if (!LoadedTheme.IsSafeRelativeAssetPath(filePart, AllowedFontExtensions, out var normalized))
            {
                issues.Add(new ThemeValidationIssue(
                    ThemeIssueSeverity.Warning,
                    path,
                    "Font file path was not valid or used an unsupported file type. Keeping the previous font"));
                return fallback;
            }

            return string.IsNullOrWhiteSpace(familyPart) ? normalized : $"{normalized}#{familyPart.Trim()}";
        }

        if (trimmed.Length > 100)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                "Font name was too long. Keeping the previous font"));
            return fallback;
        }

        return trimmed;
    }

    private static string? ValidateAssetPath(
        string? raw,
        IReadOnlySet<string> allowedExtensions,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return null;

        if (!LoadedTheme.IsSafeRelativeAssetPath(raw, allowedExtensions, out var normalized))
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                "File path was not valid or used an unsupported file type and was ignored"));
            return null;
        }

        return normalized;
    }

    private static string? ValidatePathData(
        string? raw,
        string? fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
            return null;

        if (trimmed.Length > MaxCustomPathLength)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                $"Custom icon path exceeded {MaxCustomPathLength} characters and was cleared"));
            return null;
        }

        if (!SafePathDataPattern().IsMatch(trimmed))
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                "Custom icon path contained unsupported characters and was cleared"));
            return null;
        }

        return trimmed;
    }

    private static ThemeRgba ParseColour(
        string? raw,
        ThemeRgba fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        if (ThemeColorParser.TryParse(raw, out var colour))
            return colour;

        issues.Add(new ThemeValidationIssue(
            ThemeIssueSeverity.Warning,
            path,
            $"Colour '{raw.Trim()}' could not be read. Keeping the default value"));
        return fallback;
    }

    private static ThemeRgba? ParseNullableColour(
        string? raw,
        ThemeRgba? fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        if (ThemeColorParser.TryParse(raw, out var colour))
            return colour;

        issues.Add(new ThemeValidationIssue(
            ThemeIssueSeverity.Warning,
            path,
            $"Colour '{raw.Trim()}' could not be read. Keeping the previous value"));
        return fallback;
    }

    private static TEnum ParseEnum<TEnum>(
        string? raw,
        TEnum fallback,
        string path,
        List<ThemeValidationIssue> issues) where TEnum : struct, Enum
    {
        if (raw is null)
            return fallback;

        var trimmed = raw.Trim();
        var normalized = trimmed.Replace("-", "", StringComparison.Ordinal)
            .Replace("_", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal);

        if (normalized.Length > 0 &&
            !char.IsDigit(normalized[0]) &&
            normalized[0] is not ('-' or '+') &&
            Enum.TryParse<TEnum>(normalized, ignoreCase: true, out var value) &&
            Enum.IsDefined(value))
        {
            return value;
        }

        issues.Add(new ThemeValidationIssue(
            ThemeIssueSeverity.Warning,
            path,
            $"Value '{trimmed}' is not supported here. Keeping the default value"));
        return fallback;
    }

    private static TEnum? ParseNullableEnum<TEnum>(
        string? raw,
        TEnum? fallback,
        string path,
        List<ThemeValidationIssue> issues) where TEnum : struct, Enum
    {
        if (raw is null)
            return fallback;

        var before = issues.Count;
        var value = ParseEnum(raw, fallback.GetValueOrDefault(), path, issues);
        return issues.Count == before ? value : fallback;
    }

    private static double NormalizeAngle(
        double? raw,
        double fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        var value = raw.Value;
        if (!double.IsFinite(value))
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                "Angle must be a finite number. Keeping the default value"));
            return fallback;
        }

        if (value is < 0 or > 360)
        {
            var normalized = ((value % 360) + 360) % 360;
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                "Angle was outside 0 to 360 degrees and was adjusted"));
            return normalized;
        }

        return value;
    }

    private static double FiniteDouble(
        double? raw,
        double fallback,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        if (!double.IsFinite(raw.Value))
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                "Number was not valid. Keeping the default value"));
            return fallback;
        }

        return raw.Value;
    }

    private static double ClampDouble(
        double? raw,
        double fallback,
        double min,
        double max,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        var value = raw.Value;
        if (!double.IsFinite(value))
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                "Number was not valid. Keeping the default value"));
            return fallback;
        }

        if (value < min || value > max)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                $"Value was adjusted to stay between {min} and {max}"));
            return Math.Clamp(value, min, max);
        }

        return value;
    }

    private static double? ClampNullableDouble(
        double? raw,
        double? fallback,
        double min,
        double max,
        string path,
        List<ThemeValidationIssue> issues) =>
        raw is null ? fallback : ClampDouble(raw, fallback ?? min, min, max, path, issues);

    private static int ClampInt(
        int? raw,
        int fallback,
        int min,
        int max,
        string path,
        List<ThemeValidationIssue> issues)
    {
        if (raw is null)
            return fallback;

        var value = raw.Value;
        if (value < min || value > max)
        {
            issues.Add(new ThemeValidationIssue(
                ThemeIssueSeverity.Warning,
                path,
                $"Value was adjusted to stay between {min} and {max}"));
            return Math.Clamp(value, min, max);
        }

        return value;
    }
}
