using System.Text;
using System.Text.Json;
using Lumen.Core.Theming;

namespace Lumen.Services.Theming;

/// <summary>
/// On-disk JSON shape for theme.json. Uses plain nullable setters so System.Text.Json source generation
/// preserves missing fields and lets ThemeResolver apply defaults safely under Native AOT.
/// </summary>
public sealed class ThemeFileDto
{
    public int? SchemaVersion { get; set; }
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Author { get; set; }
    public string? Version { get; set; }
    public string? Description { get; set; }
    public string? Base { get; set; }
    public string? Mode { get; set; }
    public string? Preview { get; set; }
    public ThemeColoursDto? Colours { get; set; }
    public ThemeTypographyDto? Typography { get; set; }
    public ThemeShapesDto? Shapes { get; set; }
    public LightIndicatorDto? LightIndicator { get; set; }
    public ThemeLayoutDto? Layout { get; set; }
    public BackgroundDto? Background { get; set; }
    public WeatherCardDto? WeatherCard { get; set; }
    public Dictionary<string, ThemeTimeDto>? Times { get; set; }

    public ThemeManifest ToManifest() => new()
    {
        SchemaVersion = SchemaVersion,
        Id = Id,
        Name = Name,
        Author = Author,
        Version = Version,
        Description = Description,
        Base = Base,
        Mode = Mode,
        Preview = Preview,
        Colours = Colours?.ToPatch(),
        Typography = Typography?.ToPatch(),
        Shapes = Shapes?.ToPatch(),
        LightIndicator = LightIndicator?.ToPatch(),
        Layout = Layout?.ToPatch(),
        Background = Background?.ToPatch(),
        WeatherCard = WeatherCard?.ToPatch(),
        Times = Times?.ToDictionary(kv => kv.Key, kv => kv.Value?.ToPatch() ?? new ThemeTimePatch()),
    };

    public static ThemeFileDto FromResolved(ResolvedTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        return new ThemeFileDto
        {
            SchemaVersion = ThemeSchema.CurrentVersion,
            Id = theme.Id,
            Name = theme.Name,
            Author = theme.Author,
            Version = theme.Version,
            Description = theme.Description,
            Base = theme.BaseId,
            Mode = theme.Mode.ToString(),
            Preview = theme.Preview,
            Colours = ThemeColoursDto.From(theme.Colours),
            Typography = ThemeTypographyDto.From(theme.Typography),
            Shapes = ThemeShapesDto.From(theme.Shapes),
            LightIndicator = LightIndicatorDto.From(theme.LightIndicator),
            Layout = ThemeLayoutDto.From(theme.Layout),
            Background = BackgroundDto.From(theme.Background),
            WeatherCard = WeatherCardDto.From(theme.WeatherCard),
            Times = theme.Times?.ToDictionary(kv => kv.Key.ToString().ToLowerInvariant(), kv => ThemeTimeDto.From(kv.Value, theme)),
        };
    }

    public static ThemeFileDto CreateStarterDto() => new()
    {
        SchemaVersion = ThemeSchema.CurrentVersion,
        Id = "my-theme",
        Name = "My Theme",
        Author = "Your Name",
        Version = "1.0.0",
        Description = "Custom Lumen theme built from the default look",
        Base = BuiltInThemes.DefaultId,
        Mode = nameof(ThemeMode.Dark),
        Colours = new ThemeColoursDto
        {
            Accent = "#FF60CDFF",
            WindowBackground = "#FF182230",
        },
        Shapes = new ThemeShapesDto
        {
            CardCornerRadius = 12,
        },
        LightIndicator = new LightIndicatorDto
        {
            Shape = nameof(LightIndicatorShape.RoundedSquare),
            CornerRadius = 12,
            GlowStrength = 0.2,
        },
        Layout = new ThemeLayoutDto
        {
            Sidebar = new SidebarLayoutDto { Position = nameof(SidebarPosition.Left) },
            Navigation = new NavigationLayoutDto { Mode = nameof(NavigationMode.FlipHorizontal) },
        },
        Background = new BackgroundDto
        {
            Kind = nameof(BackgroundKind.WeatherMesh),
            FollowsWeather = true,
        },
        WeatherCard = new WeatherCardDto
        {
            Style = nameof(WeatherCardStyleKind.Scene),
        },
    };

    public static string Serialize(ThemeFileDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return JsonSerializer.Serialize(dto, ThemeJsonContext.Default.ThemeFileDto);
    }

    public static ThemeFileDto? Deserialize(string json) =>
        JsonSerializer.Deserialize(json, ThemeJsonContext.Default.ThemeFileDto);

    public static ValueTask<ThemeFileDto?> DeserializeAsync(Stream stream, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return JsonSerializer.DeserializeAsync(stream, ThemeJsonContext.Default.ThemeFileDto, ct);
    }

    internal static byte[] SerializeUtf8(ThemeFileDto dto) =>
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(Serialize(dto));
}

public sealed class ThemeColoursDto
{
    public string? Accent { get; set; }
    public string? WindowBackground { get; set; }
    public string? Card { get; set; }
    public string? CardOff { get; set; }
    public string? CardProblem { get; set; }
    public string? Row { get; set; }
    public string? CardStroke { get; set; }
    public double? CardStrokeThickness { get; set; }
    public string? TextPrimary { get; set; }
    public string? TextQuiet { get; set; }
    public string? Warning { get; set; }
    public string? Danger { get; set; }
    public string? Positive { get; set; }
    public string? EditOutline { get; set; }
    public string? PanelBackground { get; set; }
    public string? PanelStroke { get; set; }
    public string? PanelDivider { get; set; }
    public string? ChipBackground { get; set; }
    public string? SubtleFill { get; set; }
    public string? ButtonFill { get; set; }
    public string? SliderTrack { get; set; }
    public string? SliderTrackDisabled { get; set; }
    public string? DimOverlay { get; set; }
    public string? Skeleton { get; set; }
    public string? SidebarMaterial { get; set; }
    public string? SidebarTint { get; set; }
    public double? SidebarTintOpacity { get; set; }
    public double? SidebarLuminosityOpacity { get; set; }
    public string? SidebarFallback { get; set; }
    public string? SidebarGradientEnd { get; set; }
    public string? CardMaterial { get; set; }
    public string? CardMode { get; set; }
    public string? CardText { get; set; }
    public string? CardTextQuiet { get; set; }
    public string? AccentText { get; set; }
    public string? ToolButton { get; set; }
    public string? ToolButtonText { get; set; }
    public string? RoomButtonOn { get; set; }
    public string? RoomButtonOnText { get; set; }
    public string? RoomButtonOff { get; set; }
    public string? RoomButtonOffText { get; set; }

    public ThemeColoursPatch ToPatch() => new()
    {
        Accent = Accent,
        WindowBackground = WindowBackground,
        Card = Card,
        CardOff = CardOff,
        CardProblem = CardProblem,
        Row = Row,
        CardStroke = CardStroke,
        CardStrokeThickness = CardStrokeThickness,
        TextPrimary = TextPrimary,
        TextQuiet = TextQuiet,
        Warning = Warning,
        Danger = Danger,
        Positive = Positive,
        EditOutline = EditOutline,
        PanelBackground = PanelBackground,
        PanelStroke = PanelStroke,
        PanelDivider = PanelDivider,
        ChipBackground = ChipBackground,
        SubtleFill = SubtleFill,
        ButtonFill = ButtonFill,
        SliderTrack = SliderTrack,
        SliderTrackDisabled = SliderTrackDisabled,
        DimOverlay = DimOverlay,
        Skeleton = Skeleton,
        SidebarMaterial = SidebarMaterial,
        SidebarTint = SidebarTint,
        SidebarTintOpacity = SidebarTintOpacity,
        SidebarLuminosityOpacity = SidebarLuminosityOpacity,
        SidebarFallback = SidebarFallback,
        SidebarGradientEnd = SidebarGradientEnd,
        CardMaterial = CardMaterial,
        CardMode = CardMode,
        CardText = CardText,
        CardTextQuiet = CardTextQuiet,
        AccentText = AccentText,
        ToolButton = ToolButton,
        ToolButtonText = ToolButtonText,
        RoomButtonOn = RoomButtonOn,
        RoomButtonOnText = RoomButtonOnText,
        RoomButtonOff = RoomButtonOff,
        RoomButtonOffText = RoomButtonOffText,
    };

    public static ThemeColoursDto From(ThemeColours c) => new()
    {
        Accent = c.Accent.ToHex(),
        WindowBackground = c.WindowBackground.ToHex(),
        Card = c.Card.ToHex(),
        CardOff = c.CardOff.ToHex(),
        CardProblem = c.CardProblem.ToHex(),
        Row = c.Row.ToHex(),
        CardStroke = c.CardStroke.ToHex(),
        CardStrokeThickness = c.CardStrokeThickness,
        TextPrimary = c.TextPrimary.ToHex(),
        TextQuiet = c.TextQuiet.ToHex(),
        Warning = c.Warning.ToHex(),
        Danger = c.Danger.ToHex(),
        Positive = c.Positive.ToHex(),
        EditOutline = c.EditOutline.ToHex(),
        PanelBackground = c.PanelBackground.ToHex(),
        PanelStroke = c.PanelStroke.ToHex(),
        PanelDivider = c.PanelDivider.ToHex(),
        ChipBackground = c.ChipBackground.ToHex(),
        SubtleFill = c.SubtleFill.ToHex(),
        ButtonFill = c.ButtonFill.ToHex(),
        SliderTrack = c.SliderTrack.ToHex(),
        SliderTrackDisabled = c.SliderTrackDisabled.ToHex(),
        DimOverlay = c.DimOverlay.ToHex(),
        Skeleton = c.Skeleton.ToHex(),
        SidebarMaterial = c.SidebarMaterial.ToString(),
        SidebarTint = c.SidebarTint.ToHex(),
        SidebarTintOpacity = c.SidebarTintOpacity,
        SidebarLuminosityOpacity = c.SidebarLuminosityOpacity,
        SidebarFallback = c.SidebarFallback.ToHex(),
        SidebarGradientEnd = c.SidebarGradientEnd?.ToHex(),
        CardMaterial = c.CardMaterial.ToString(),
        CardMode = c.CardMode?.ToString(),
        CardText = c.CardText?.ToHex(),
        CardTextQuiet = c.CardTextQuiet?.ToHex(),
        AccentText = c.AccentText?.ToHex(),
        ToolButton = c.ToolButton?.ToHex(),
        ToolButtonText = c.ToolButtonText?.ToHex(),
        RoomButtonOn = c.RoomButtonOn?.ToHex(),
        RoomButtonOnText = c.RoomButtonOnText?.ToHex(),
        RoomButtonOff = c.RoomButtonOff?.ToHex(),
        RoomButtonOffText = c.RoomButtonOffText?.ToHex(),
    };
}

public sealed class ThemeTypographyDto
{
    public string? DisplayFont { get; set; }
    public string? BodyFont { get; set; }
    public string? MonoFont { get; set; }
    public double? TitleScale { get; set; }
    public double? BodyScale { get; set; }
    public string? TitleWeight { get; set; }
    public double? LetterSpacing { get; set; }
    public bool? DisplayFontOnHeadings { get; set; }

    public ThemeTypographyPatch ToPatch() => new()
    {
        DisplayFont = DisplayFont,
        BodyFont = BodyFont,
        MonoFont = MonoFont,
        TitleScale = TitleScale,
        BodyScale = BodyScale,
        TitleWeight = TitleWeight,
        LetterSpacing = LetterSpacing,
        DisplayFontOnHeadings = DisplayFontOnHeadings,
    };

    public static ThemeTypographyDto From(ThemeTypography t) => new()
    {
        DisplayFont = t.DisplayFont,
        BodyFont = t.BodyFont,
        MonoFont = t.MonoFont,
        TitleScale = t.TitleScale,
        BodyScale = t.BodyScale,
        TitleWeight = t.TitleWeight.ToString(),
        LetterSpacing = t.LetterSpacing,
        DisplayFontOnHeadings = t.DisplayFontOnHeadings,
    };
}

public sealed class ThemeShapesDto
{
    public double? CardCornerRadius { get; set; }
    public double? RowCornerRadius { get; set; }
    public double? ControlCornerRadius { get; set; }
    public double? PillCornerRadius { get; set; }
    public double? SmallCornerRadius { get; set; }
    public double? SliderTrackThickness { get; set; }
    public double? SliderThumbSize { get; set; }
    public double? SliderCornerRadius { get; set; }
    public List<ArtworkLayerDto>? SliderHandleArtwork { get; set; }
    public string? SliderHandleFill { get; set; }
    public string? SliderHandleBorder { get; set; }
    public double? SliderHandleBorderThickness { get; set; }

    public ThemeShapesPatch ToPatch() => new()
    {
        CardCornerRadius = CardCornerRadius,
        RowCornerRadius = RowCornerRadius,
        ControlCornerRadius = ControlCornerRadius,
        PillCornerRadius = PillCornerRadius,
        SmallCornerRadius = SmallCornerRadius,
        SliderTrackThickness = SliderTrackThickness,
        SliderThumbSize = SliderThumbSize,
        SliderCornerRadius = SliderCornerRadius,
        SliderHandleArtwork = ArtworkLayerDto.ToPatches(SliderHandleArtwork),
        SliderHandleFill = SliderHandleFill,
        SliderHandleBorder = SliderHandleBorder,
        SliderHandleBorderThickness = SliderHandleBorderThickness,
    };

    public static ThemeShapesDto From(ThemeShapes s) => new()
    {
        CardCornerRadius = s.CardCornerRadius,
        RowCornerRadius = s.RowCornerRadius,
        ControlCornerRadius = s.ControlCornerRadius,
        PillCornerRadius = s.PillCornerRadius,
        SmallCornerRadius = s.SmallCornerRadius,
        SliderTrackThickness = s.SliderTrackThickness,
        SliderThumbSize = s.SliderThumbSize,
        SliderCornerRadius = s.SliderCornerRadius,
        SliderHandleArtwork = ArtworkLayerDto.From(s.SliderHandleArtwork),
        SliderHandleFill = s.SliderHandleFill?.ToHex(),
        SliderHandleBorder = s.SliderHandleBorder?.ToHex(),
        SliderHandleBorderThickness = s.SliderHandleBorderThickness,
    };
}

public sealed class LightIndicatorDto
{
    public string? Shape { get; set; }
    public double? CornerRadius { get; set; }
    public string? CustomPath { get; set; }
    public string? Glyph { get; set; }
    public string? GlyphPath { get; set; }
    public double? GlyphScale { get; set; }
    public string? OffFill { get; set; }
    public string? OffGlyph { get; set; }
    public double? GlowStrength { get; set; }
    public double? BorderThickness { get; set; }
    public string? BorderColour { get; set; }
    public bool? BorderUsesLightColour { get; set; }
    public List<ArtworkLayerDto>? Artwork { get; set; }

    public LightIndicatorPatch ToPatch() => new()
    {
        Shape = Shape,
        CornerRadius = CornerRadius,
        CustomPath = CustomPath,
        Glyph = Glyph,
        GlyphPath = GlyphPath,
        GlyphScale = GlyphScale,
        OffFill = OffFill,
        OffGlyph = OffGlyph,
        GlowStrength = GlowStrength,
        BorderThickness = BorderThickness,
        BorderColour = BorderColour,
        BorderUsesLightColour = BorderUsesLightColour,
        Artwork = ArtworkLayerDto.ToPatches(Artwork),
    };

    public static LightIndicatorDto From(LightIndicatorStyle i) => new()
    {
        Shape = i.Shape.ToString(),
        CornerRadius = i.CornerRadius,
        CustomPath = i.CustomPath,
        Glyph = i.Glyph,
        GlyphPath = i.GlyphPath,
        GlyphScale = i.GlyphScale,
        OffFill = i.OffFill.ToHex(),
        OffGlyph = i.OffGlyph.ToHex(),
        GlowStrength = i.GlowStrength,
        BorderThickness = i.BorderThickness,
        BorderColour = i.BorderColour?.ToHex(),
        BorderUsesLightColour = i.BorderUsesLightColour,
        Artwork = ArtworkLayerDto.From(i.Artwork),
    };
}

public sealed class ArtworkLayerDto
{
    public string? Path { get; set; }
    public string? Fill { get; set; }
    public string? Stroke { get; set; }
    public double? StrokeThickness { get; set; }
    public double? Opacity { get; set; }

    public static List<ArtworkLayerPatch>? ToPatches(List<ArtworkLayerDto>? layers) =>
        layers?.Select(l => new ArtworkLayerPatch(l?.Path, l?.Fill, l?.Stroke, l?.StrokeThickness, l?.Opacity)).ToList();

    public static List<ArtworkLayerDto>? From(IReadOnlyList<ArtworkLayer>? layers) =>
        layers?.Select(l => new ArtworkLayerDto
        {
            Path = l.Path,
            Fill = l.Fill?.ToHex(),
            Stroke = l.Stroke?.ToHex(),
            StrokeThickness = l.StrokeThickness,
            Opacity = l.Opacity,
        }).ToList();
}

public sealed class ThemeLayoutDto
{
    public SidebarLayoutDto? Sidebar { get; set; }
    public StatusStripLayoutDto? StatusStrip { get; set; }
    public NavigationLayoutDto? Navigation { get; set; }
    public HomeLayoutDto? Home { get; set; }
    public MusicLayoutDto? Music { get; set; }
    public MotionSettingsDto? Motion { get; set; }

    public ThemeLayoutPatch ToPatch() => new()
    {
        Sidebar = Sidebar?.ToPatch(),
        StatusStrip = StatusStrip?.ToPatch(),
        Navigation = Navigation?.ToPatch(),
        Home = Home?.ToPatch(),
        Music = Music?.ToPatch(),
        Motion = Motion?.ToPatch(),
    };

    public static ThemeLayoutDto From(ThemeLayout l) => new()
    {
        Sidebar = SidebarLayoutDto.From(l.Sidebar),
        StatusStrip = StatusStripLayoutDto.From(l.StatusStrip),
        Navigation = NavigationLayoutDto.From(l.Navigation),
        Home = HomeLayoutDto.From(l.Home),
        Music = MusicLayoutDto.From(l.Music),
        Motion = MotionSettingsDto.From(l.Motion),
    };
}

public sealed class SidebarLayoutDto
{
    public string? Position { get; set; }
    public double? Width { get; set; }
    public double? BarHeight { get; set; }
    public double? Margin { get; set; }
    public string? Scope { get; set; }

    public SidebarLayoutPatch ToPatch() => new()
    {
        Position = Position,
        Width = Width,
        BarHeight = BarHeight,
        Margin = Margin,
        Scope = Scope,
    };

    public static SidebarLayoutDto From(SidebarLayout s) => new()
    {
        Position = s.Position.ToString(),
        Width = s.Width,
        BarHeight = s.BarHeight,
        Margin = s.Margin,
        Scope = s.Scope.ToString(),
    };
}

public sealed class StatusStripLayoutDto
{
    public string? Position { get; set; }
    public double? Height { get; set; }
    public bool? ShowBrand { get; set; }

    public StatusStripLayoutPatch ToPatch() => new()
    {
        Position = Position,
        Height = Height,
        ShowBrand = ShowBrand,
    };

    public static StatusStripLayoutDto From(StatusStripLayout s) => new()
    {
        Position = s.Position.ToString(),
        Height = s.Height,
        ShowBrand = s.ShowBrand,
    };
}

public sealed class NavigationLayoutDto
{
    public string? Mode { get; set; }
    public string? PagerPosition { get; set; }
    public bool? ShowPagerArrows { get; set; }

    public NavigationLayoutPatch ToPatch() => new()
    {
        Mode = Mode,
        PagerPosition = PagerPosition,
        ShowPagerArrows = ShowPagerArrows,
    };

    public static NavigationLayoutDto From(NavigationLayout n) => new()
    {
        Mode = n.Mode.ToString(),
        PagerPosition = n.PagerPosition.ToString(),
        ShowPagerArrows = n.ShowPagerArrows,
    };
}

public sealed class HomeLayoutDto
{
    public bool? HeaderVisible { get; set; }
    public string? GreetingAlignment { get; set; }
    public double? ContentPadding { get; set; }

    public HomeLayoutPatch ToPatch() => new()
    {
        HeaderVisible = HeaderVisible,
        GreetingAlignment = GreetingAlignment,
        ContentPadding = ContentPadding,
    };

    public static HomeLayoutDto From(HomeLayoutTheme h) => new()
    {
        HeaderVisible = h.HeaderVisible,
        GreetingAlignment = h.GreetingAlignment.ToString(),
        ContentPadding = h.ContentPadding,
    };
}

public sealed class MusicLayoutDto
{
    public bool? AllowAlbumGlow { get; set; }
    public bool? ShowPanel { get; set; }

    public MusicLayoutPatch ToPatch() => new()
    {
        AllowAlbumGlow = AllowAlbumGlow,
        ShowPanel = ShowPanel,
    };

    public static MusicLayoutDto From(MusicLayout m) => new()
    {
        AllowAlbumGlow = m.AllowAlbumGlow,
        ShowPanel = m.ShowPanel,
    };
}

public sealed class MotionSettingsDto
{
    public string? PageTransition { get; set; }
    public double? Speed { get; set; }
    public bool? EnablePanelSlides { get; set; }

    public MotionSettingsPatch ToPatch() => new()
    {
        PageTransition = PageTransition,
        Speed = Speed,
        EnablePanelSlides = EnablePanelSlides,
    };

    public static MotionSettingsDto From(MotionSettings m) => new()
    {
        PageTransition = m.PageTransition.ToString(),
        Speed = m.Speed,
        EnablePanelSlides = m.EnablePanelSlides,
    };
}

public sealed class BackgroundDto
{
    public string? Kind { get; set; }
    public string? Colour { get; set; }
    public double? Angle { get; set; }
    public double? CenterX { get; set; }
    public double? CenterY { get; set; }
    public List<GradientStopDto>? Stops { get; set; }
    public List<string>? MeshPools { get; set; }
    public Dictionary<string, List<string>>? WeatherPalettes { get; set; }
    public string? Image { get; set; }
    public Dictionary<string, string>? TimeImages { get; set; }
    public string? ImageStretch { get; set; }
    public List<OrbDto>? Orbs { get; set; }
    public List<List<string>>? Keyframes { get; set; }
    public double? CycleSeconds { get; set; }
    public int? ParticleCount { get; set; }
    public string? ParticleColour { get; set; }
    public string? ScrimColour { get; set; }
    public bool? FollowsWeather { get; set; }

    public BackgroundPatch ToPatch() => new()
    {
        Kind = Kind,
        Colour = Colour,
        Angle = Angle,
        CenterX = CenterX,
        CenterY = CenterY,
        Stops = Stops?.Select(s => new GradientStopPatch(s?.Colour, s?.Offset)).ToList(),
        MeshPools = MeshPools,
        WeatherPalettes = WeatherPalettes?.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<string>)(kv.Value ?? []),
            StringComparer.OrdinalIgnoreCase),
        Image = Image,
        TimeImages = TimeImages,
        ImageStretch = ImageStretch,
        Orbs = Orbs?.Select(o => new OrbPatch(o?.Colour, o?.Size, o?.X, o?.Y, o?.MoveX, o?.MoveY, o?.Seconds, o?.Opacity)).ToList(),
        Keyframes = Keyframes?.Select(frame => (IReadOnlyList<string>)(frame ?? [])).ToList(),
        CycleSeconds = CycleSeconds,
        ParticleCount = ParticleCount,
        ParticleColour = ParticleColour,
        ScrimColour = ScrimColour,
        FollowsWeather = FollowsWeather,
    };

    public static BackgroundDto From(BackgroundDefinition b) => new()
    {
        Kind = b.Kind.ToString(),
        Colour = b.Colour.ToHex(),
        Angle = b.Angle,
        CenterX = b.CenterX,
        CenterY = b.CenterY,
        Stops = b.Stops.Count == 0 ? null : [.. b.Stops.Select(s => new GradientStopDto { Colour = s.Colour.ToHex(), Offset = s.Offset })],
        MeshPools = b.MeshPools.Count == 0 ? null : [.. b.MeshPools.Select(c => c.ToHex())],
        WeatherPalettes = b.WeatherPalettes.Count == 0
            ? null
            : b.WeatherPalettes.ToDictionary(kv => kv.Key, kv => kv.Value.Select(c => c.ToHex()).ToList(), StringComparer.OrdinalIgnoreCase),
        Image = b.Image,
        TimeImages = b.TimeImages.Count == 0 ? null : new Dictionary<string, string>(b.TimeImages, StringComparer.OrdinalIgnoreCase),
        ImageStretch = b.ImageStretch.ToString(),
        Orbs = b.Orbs.Count == 0 ? null : [.. b.Orbs.Select(OrbDto.From)],
        Keyframes = b.Keyframes.Count == 0 ? null : [.. b.Keyframes.Select(f => f.Select(c => c.ToHex()).ToList())],
        CycleSeconds = b.CycleSeconds,
        ParticleCount = b.ParticleCount,
        ParticleColour = b.ParticleColour.ToHex(),
        ScrimColour = b.ScrimColour?.ToHex(),
        FollowsWeather = b.FollowsWeather,
    };
}

public sealed class GradientStopDto
{
    public string? Colour { get; set; }
    public double? Offset { get; set; }
}

public sealed class OrbDto
{
    public string? Colour { get; set; }
    public double? Size { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? MoveX { get; set; }
    public double? MoveY { get; set; }
    public double? Seconds { get; set; }
    public double? Opacity { get; set; }

    public static OrbDto From(OrbSpec o) => new()
    {
        Colour = o.Colour.ToHex(),
        Size = o.Size,
        X = o.X,
        Y = o.Y,
        MoveX = o.MoveX,
        MoveY = o.MoveY,
        Seconds = o.Seconds,
        Opacity = o.Opacity,
    };
}

public sealed class WeatherCardDto
{
    public string? Style { get; set; }
    public string? Fill { get; set; }
    public string? Border { get; set; }
    public double? BorderThickness { get; set; }
    public string? InnerLine { get; set; }
    public double? InnerLineInset { get; set; }
    public string? Divider { get; set; }
    public string? Text { get; set; }
    public string? QuietText { get; set; }
    public string? Icon { get; set; }
    public string? SunIcon { get; set; }
    public string? ValueBox { get; set; }
    public double? ValueBoxRadius { get; set; }
    public string? ValueText { get; set; }

    public WeatherCardPatch ToPatch() => new()
    {
        Style = Style,
        Fill = Fill,
        Border = Border,
        BorderThickness = BorderThickness,
        InnerLine = InnerLine,
        InnerLineInset = InnerLineInset,
        Divider = Divider,
        Text = Text,
        QuietText = QuietText,
        Icon = Icon,
        SunIcon = SunIcon,
        ValueBox = ValueBox,
        ValueBoxRadius = ValueBoxRadius,
        ValueText = ValueText,
    };

    public static WeatherCardDto From(WeatherCardTheme w) => new()
    {
        Style = w.Style.ToString(),
        Fill = w.Fill?.ToHex(),
        Border = w.Border?.ToHex(),
        BorderThickness = w.BorderThickness,
        InnerLine = w.InnerLine?.ToHex(),
        InnerLineInset = w.InnerLineInset,
        Divider = w.Divider?.ToHex(),
        Text = w.Text?.ToHex(),
        QuietText = w.QuietText?.ToHex(),
        Icon = w.Icon?.ToHex(),
        SunIcon = w.SunIcon?.ToHex(),
        ValueBox = w.ValueBox?.ToHex(),
        ValueBoxRadius = w.ValueBoxRadius,
        ValueText = w.ValueText?.ToHex(),
    };
}

/// <summary>One entry in "times". Any section it leaves out keeps the main value.</summary>
public sealed class ThemeTimeDto
{
    public string? Mode { get; set; }
    public ThemeColoursDto? Colours { get; set; }
    public ThemeTypographyDto? Typography { get; set; }
    public ThemeShapesDto? Shapes { get; set; }
    public LightIndicatorDto? LightIndicator { get; set; }
    public ThemeLayoutDto? Layout { get; set; }
    public BackgroundDto? Background { get; set; }
    public WeatherCardDto? WeatherCard { get; set; }

    public ThemeTimePatch ToPatch() => new()
    {
        Mode = Mode,
        Colours = Colours?.ToPatch(),
        Typography = Typography?.ToPatch(),
        Shapes = Shapes?.ToPatch(),
        LightIndicator = LightIndicator?.ToPatch(),
        Layout = Layout?.ToPatch(),
        Background = Background?.ToPatch(),
        WeatherCard = WeatherCard?.ToPatch(),
    };

    public static ThemeTimeDto From(ResolvedTheme time, ResolvedTheme main)
    {
        var shapes = ThemeShapesDto.From(time.Shapes);
        var indicator = LightIndicatorDto.From(time.LightIndicator);
        var background = BackgroundDto.From(time.Background);

        // Missing means "same as main", so anything this time clears is written out as empty.
        if (main.Shapes.SliderHandleArtwork is not null)
            shapes.SliderHandleArtwork ??= [];
        if (main.LightIndicator.CustomPath is not null)
            indicator.CustomPath ??= "";
        if (main.LightIndicator.GlyphPath is not null)
            indicator.GlyphPath ??= "";
        if (main.LightIndicator.Artwork is not null)
            indicator.Artwork ??= [];
        if (main.Background.Stops.Count > 0)
            background.Stops ??= [];
        if (main.Background.Orbs.Count > 0)
            background.Orbs ??= [];
        if (main.Background.Keyframes.Count > 0)
            background.Keyframes ??= [];

        return new ThemeTimeDto
        {
            Mode = time.Mode.ToString(),
            Colours = ThemeColoursDto.From(time.Colours),
            Typography = ThemeTypographyDto.From(time.Typography),
            Shapes = shapes,
            LightIndicator = indicator,
            Layout = ThemeLayoutDto.From(time.Layout),
            Background = background,
            WeatherCard = WeatherCardDto.From(time.WeatherCard),
        };
    }
}
