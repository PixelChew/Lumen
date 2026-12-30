namespace Lumen.Core.Theming;

public static class ThemeSchema
{
    public const int CurrentVersion = 1;
}

public enum ThemeMode { Dark, Light }
public enum SurfaceMaterial { Acrylic, Solid, Transparent, Gradient }
public enum CardMaterial { Solid, Acrylic }
public enum ThemeFontWeight { Light, Normal, Medium, SemiBold, Bold }
public enum LightIndicatorShape { Circle, RoundedSquare, Square, Squircle, Diamond, Pill, Custom }
public enum SidebarPosition { Left, Right, Top, Bottom, Hidden }
public enum SidebarScope { AllExceptSystem, HomeAndLightsOnly, Always }
public enum StatusStripPosition { Top, Bottom, Hidden }
public enum NavigationMode { FlipHorizontal, TabBarTop, TabBarBottom, DockBottom, DockLeft }
public enum PagerPosition { TopRight, TopCenter, BottomCenter, Hidden }
public enum HorizontalAlign { Left, Center, Right }
public enum PageTransitionKind { Slide, Fade, None }
public enum BackgroundKind
{
    WeatherMesh,
    Solid,
    LinearGradient,
    RadialGradient,
    Mesh,
    Image,
    AnimatedOrbs,
    AnimatedGradient,
    AnimatedAurora,
    AnimatedParticles,
}
public enum ImageStretchMode { UniformToFill, Fill, Uniform }
public enum WeatherCardStyleKind { Scene, TintedCard, Custom }
public enum ThemeTime { Dawn, Day, Sunset, Night }
public enum ThemeIssueSeverity { Warning, Error }

public sealed record GradientStopSpec(ThemeRgba Colour, double Offset);

public sealed record OrbSpec(
    ThemeRgba Colour,
    double Size,
    double X,
    double Y,
    double MoveX,
    double MoveY,
    double Seconds,
    double Opacity);

/// <summary>One drawn layer in a 100 x 100 space. Layers are never stretched and draw in order.</summary>
public sealed record ArtworkLayer(
    string Path,
    ThemeRgba? Fill,
    ThemeRgba? Stroke,
    double StrokeThickness,
    double Opacity);

public sealed record ThemeValidationIssue(ThemeIssueSeverity Severity, string Path, string Message);

public sealed record ThemeValidationResult(ResolvedTheme Theme, IReadOnlyList<ThemeValidationIssue> Issues)
{
    public bool HasErrors => Issues.Any(i => i.Severity == ThemeIssueSeverity.Error);
}

public sealed record ThemeImportResult(
    bool Succeeded,
    ThemeSummary? Theme,
    string Message,
    IReadOnlyList<ThemeValidationIssue> Issues);

public sealed record ThemeColours(
    ThemeRgba Accent,
    ThemeRgba WindowBackground,
    ThemeRgba Card,
    ThemeRgba CardOff,
    ThemeRgba CardProblem,
    ThemeRgba Row,
    ThemeRgba CardStroke,
    double CardStrokeThickness,
    ThemeRgba TextPrimary,
    ThemeRgba TextQuiet,
    ThemeRgba Warning,
    ThemeRgba Danger,
    ThemeRgba Positive,
    ThemeRgba EditOutline,
    ThemeRgba PanelBackground,
    ThemeRgba PanelStroke,
    ThemeRgba PanelDivider,
    ThemeRgba ChipBackground,
    ThemeRgba SubtleFill,
    ThemeRgba ButtonFill,
    ThemeRgba SliderTrack,
    ThemeRgba SliderTrackDisabled,
    ThemeRgba DimOverlay,
    ThemeRgba Skeleton,
    SurfaceMaterial SidebarMaterial,
    ThemeRgba SidebarTint,
    double SidebarTintOpacity,
    double SidebarLuminosityOpacity,
    ThemeRgba SidebarFallback,
    ThemeRgba? SidebarGradientEnd,
    CardMaterial CardMaterial,
    ThemeMode? CardMode = null, // Null means the same as Mode
    ThemeRgba? CardText = null,
    ThemeRgba? CardTextQuiet = null,
    ThemeRgba? AccentText = null,
    ThemeRgba? ToolButton = null,
    ThemeRgba? ToolButtonText = null,
    ThemeRgba? RoomButtonOn = null,
    ThemeRgba? RoomButtonOnText = null,
    ThemeRgba? RoomButtonOff = null,
    ThemeRgba? RoomButtonOffText = null);

public sealed record ThemeTypography(
    string DisplayFont,
    string BodyFont,
    string MonoFont,
    double TitleScale,
    double BodyScale,
    ThemeFontWeight TitleWeight,
    double LetterSpacing,
    bool DisplayFontOnHeadings = false);

public sealed record ThemeShapes(
    double CardCornerRadius,
    double RowCornerRadius,
    double ControlCornerRadius,
    double PillCornerRadius,
    double SmallCornerRadius,
    double SliderTrackThickness,
    double SliderThumbSize,
    double SliderCornerRadius,
    IReadOnlyList<ArtworkLayer>? SliderHandleArtwork = null, // Drawn on a round handle
    ThemeRgba? SliderHandleFill = null, // Null means the accent
    ThemeRgba? SliderHandleBorder = null,
    double SliderHandleBorderThickness = 0);

/// <summary>
/// Styles the indicator around a bulb's real colour. Intentionally provides no way to override what a lit light is set to.
/// </summary>
public sealed record LightIndicatorStyle(
    LightIndicatorShape Shape,
    double? CornerRadius,
    string? CustomPath,
    string Glyph,
    string? GlyphPath,
    double GlyphScale,
    ThemeRgba OffFill,
    ThemeRgba OffGlyph,
    double GlowStrength,
    double BorderThickness,
    ThemeRgba? BorderColour,
    bool BorderUsesLightColour,
    IReadOnlyList<ArtworkLayer>? Artwork = null); // Drawn in place of the glyph

public sealed record SidebarLayout(
    SidebarPosition Position,
    double Width,
    double BarHeight,
    double Margin,
    SidebarScope Scope);

public sealed record StatusStripLayout(
    StatusStripPosition Position,
    double Height,
    bool ShowBrand);

public sealed record NavigationLayout(
    NavigationMode Mode,
    PagerPosition PagerPosition,
    bool ShowPagerArrows);

public sealed record HomeLayoutTheme(
    bool HeaderVisible,
    HorizontalAlign GreetingAlignment,
    double ContentPadding);

public sealed record MusicLayout(
    bool AllowAlbumGlow,
    bool ShowPanel = false);

public sealed record MotionSettings(
    PageTransitionKind PageTransition,
    double Speed,
    bool EnablePanelSlides);

public sealed record ThemeLayout(
    SidebarLayout Sidebar,
    StatusStripLayout StatusStrip,
    NavigationLayout Navigation,
    HomeLayoutTheme Home,
    MusicLayout Music,
    MotionSettings Motion);

public sealed record BackgroundDefinition(
    BackgroundKind Kind,
    ThemeRgba Colour,
    double Angle,
    double CenterX,
    double CenterY,
    IReadOnlyList<GradientStopSpec> Stops,
    IReadOnlyList<ThemeRgba> MeshPools,
    IReadOnlyDictionary<string, IReadOnlyList<ThemeRgba>> WeatherPalettes,
    string? Image,
    IReadOnlyDictionary<string, string> TimeImages,
    ImageStretchMode ImageStretch,
    IReadOnlyList<OrbSpec> Orbs,
    IReadOnlyList<IReadOnlyList<ThemeRgba>> Keyframes,
    double CycleSeconds,
    int ParticleCount,
    ThemeRgba ParticleColour,
    ThemeRgba? ScrimColour,
    bool FollowsWeather);

/// <summary>The settings after Style are for Custom. Each works alone, and null leaves that part off or as normal.</summary>
public sealed record WeatherCardTheme(
    WeatherCardStyleKind Style,
    ThemeRgba? Fill = null,
    ThemeRgba? Border = null,
    double BorderThickness = 1,
    ThemeRgba? InnerLine = null,
    double InnerLineInset = 5,
    ThemeRgba? Divider = null,
    ThemeRgba? Text = null,
    ThemeRgba? QuietText = null,
    ThemeRgba? Icon = null,
    ThemeRgba? SunIcon = null,
    ThemeRgba? ValueBox = null,
    double ValueBoxRadius = 4,
    ThemeRgba? ValueText = null);

/// <summary>
/// A complete theme. <see cref="Times"/> holds the same theme with each time's section applied, only for times the file defines.
/// </summary>
public sealed record ResolvedTheme(
    string Id,
    string Name,
    string Author,
    string Version,
    string Description,
    string? BaseId,
    bool IsBuiltIn,
    ThemeMode Mode,
    ThemeColours Colours,
    ThemeTypography Typography,
    ThemeShapes Shapes,
    LightIndicatorStyle LightIndicator,
    ThemeLayout Layout,
    BackgroundDefinition Background,
    WeatherCardTheme WeatherCard,
    string? Preview = null,
    IReadOnlyDictionary<ThemeTime, ResolvedTheme>? Times = null);

// Raw manifest patches keep colours and enums as strings so invalid inputs produce warnings instead of throwing.

public sealed record GradientStopPatch(string? Colour = null, double? Offset = null);

public sealed record OrbPatch(
    string? Colour = null,
    double? Size = null,
    double? X = null,
    double? Y = null,
    double? MoveX = null,
    double? MoveY = null,
    double? Seconds = null,
    double? Opacity = null);

public sealed record ArtworkLayerPatch(
    string? Path = null,
    string? Fill = null,
    string? Stroke = null,
    double? StrokeThickness = null,
    double? Opacity = null);

public sealed record ThemeColoursPatch
{
    public string? Accent { get; init; }
    public string? WindowBackground { get; init; }
    public string? Card { get; init; }
    public string? CardOff { get; init; }
    public string? CardProblem { get; init; }
    public string? Row { get; init; }
    public string? CardStroke { get; init; }
    public double? CardStrokeThickness { get; init; }
    public string? TextPrimary { get; init; }
    public string? TextQuiet { get; init; }
    public string? Warning { get; init; }
    public string? Danger { get; init; }
    public string? Positive { get; init; }
    public string? EditOutline { get; init; }
    public string? PanelBackground { get; init; }
    public string? PanelStroke { get; init; }
    public string? PanelDivider { get; init; }
    public string? ChipBackground { get; init; }
    public string? SubtleFill { get; init; }
    public string? ButtonFill { get; init; }
    public string? SliderTrack { get; init; }
    public string? SliderTrackDisabled { get; init; }
    public string? DimOverlay { get; init; }
    public string? Skeleton { get; init; }
    public string? SidebarMaterial { get; init; }
    public string? SidebarTint { get; init; }
    public double? SidebarTintOpacity { get; init; }
    public double? SidebarLuminosityOpacity { get; init; }
    public string? SidebarFallback { get; init; }
    public string? SidebarGradientEnd { get; init; }
    public string? CardMaterial { get; init; }
    public string? CardMode { get; init; }
    public string? CardText { get; init; }
    public string? CardTextQuiet { get; init; }
    public string? AccentText { get; init; }
    public string? ToolButton { get; init; }
    public string? ToolButtonText { get; init; }
    public string? RoomButtonOn { get; init; }
    public string? RoomButtonOnText { get; init; }
    public string? RoomButtonOff { get; init; }
    public string? RoomButtonOffText { get; init; }
}

public sealed record ThemeTypographyPatch
{
    public string? DisplayFont { get; init; }
    public string? BodyFont { get; init; }
    public string? MonoFont { get; init; }
    public double? TitleScale { get; init; }
    public double? BodyScale { get; init; }
    public string? TitleWeight { get; init; }
    public double? LetterSpacing { get; init; }
    public bool? DisplayFontOnHeadings { get; init; }
}

public sealed record ThemeShapesPatch
{
    public double? CardCornerRadius { get; init; }
    public double? RowCornerRadius { get; init; }
    public double? ControlCornerRadius { get; init; }
    public double? PillCornerRadius { get; init; }
    public double? SmallCornerRadius { get; init; }
    public double? SliderTrackThickness { get; init; }
    public double? SliderThumbSize { get; init; }
    public double? SliderCornerRadius { get; init; }
    public IReadOnlyList<ArtworkLayerPatch>? SliderHandleArtwork { get; init; }
    public string? SliderHandleFill { get; init; }
    public string? SliderHandleBorder { get; init; }
    public double? SliderHandleBorderThickness { get; init; }
}

public sealed record LightIndicatorPatch
{
    public string? Shape { get; init; }
    public double? CornerRadius { get; init; }
    public string? CustomPath { get; init; }
    public string? Glyph { get; init; }
    public string? GlyphPath { get; init; }
    public double? GlyphScale { get; init; }
    public string? OffFill { get; init; }
    public string? OffGlyph { get; init; }
    public double? GlowStrength { get; init; }
    public double? BorderThickness { get; init; }
    public string? BorderColour { get; init; }
    public bool? BorderUsesLightColour { get; init; }
    public IReadOnlyList<ArtworkLayerPatch>? Artwork { get; init; }
}

public sealed record SidebarLayoutPatch
{
    public string? Position { get; init; }
    public double? Width { get; init; }
    public double? BarHeight { get; init; }
    public double? Margin { get; init; }
    public string? Scope { get; init; }
}

public sealed record StatusStripLayoutPatch
{
    public string? Position { get; init; }
    public double? Height { get; init; }
    public bool? ShowBrand { get; init; }
}

public sealed record NavigationLayoutPatch
{
    public string? Mode { get; init; }
    public string? PagerPosition { get; init; }
    public bool? ShowPagerArrows { get; init; }
}

public sealed record HomeLayoutPatch
{
    public bool? HeaderVisible { get; init; }
    public string? GreetingAlignment { get; init; }
    public double? ContentPadding { get; init; }
}

public sealed record MusicLayoutPatch
{
    public bool? AllowAlbumGlow { get; init; }
    public bool? ShowPanel { get; init; }
}

public sealed record MotionSettingsPatch
{
    public string? PageTransition { get; init; }
    public double? Speed { get; init; }
    public bool? EnablePanelSlides { get; init; }
}

public sealed record ThemeLayoutPatch
{
    public SidebarLayoutPatch? Sidebar { get; init; }
    public StatusStripLayoutPatch? StatusStrip { get; init; }
    public NavigationLayoutPatch? Navigation { get; init; }
    public HomeLayoutPatch? Home { get; init; }
    public MusicLayoutPatch? Music { get; init; }
    public MotionSettingsPatch? Motion { get; init; }
}

public sealed record BackgroundPatch
{
    public string? Kind { get; init; }
    public string? Colour { get; init; }
    public double? Angle { get; init; }
    public double? CenterX { get; init; }
    public double? CenterY { get; init; }
    public IReadOnlyList<GradientStopPatch>? Stops { get; init; }
    public IReadOnlyList<string>? MeshPools { get; init; }
    public IReadOnlyDictionary<string, IReadOnlyList<string>>? WeatherPalettes { get; init; }
    public string? Image { get; init; }
    public IReadOnlyDictionary<string, string>? TimeImages { get; init; }
    public string? ImageStretch { get; init; }
    public IReadOnlyList<OrbPatch>? Orbs { get; init; }
    public IReadOnlyList<IReadOnlyList<string>>? Keyframes { get; init; }
    public double? CycleSeconds { get; init; }
    public int? ParticleCount { get; init; }
    public string? ParticleColour { get; init; }
    public string? ScrimColour { get; init; }
    public bool? FollowsWeather { get; init; }
}

public sealed record WeatherCardPatch
{
    public string? Style { get; init; }
    public string? Fill { get; init; }
    public string? Border { get; init; }
    public double? BorderThickness { get; init; }
    public string? InnerLine { get; init; }
    public double? InnerLineInset { get; init; }
    public string? Divider { get; init; }
    public string? Text { get; init; }
    public string? QuietText { get; init; }
    public string? Icon { get; init; }
    public string? SunIcon { get; init; }
    public string? ValueBox { get; init; }
    public double? ValueBoxRadius { get; init; }
    public string? ValueText { get; init; }
}

/// <summary>What a theme changes at one time of day. Anything missing keeps the main value.</summary>
public sealed record ThemeTimePatch
{
    public string? Mode { get; init; }
    public ThemeColoursPatch? Colours { get; init; }
    public ThemeTypographyPatch? Typography { get; init; }
    public ThemeShapesPatch? Shapes { get; init; }
    public LightIndicatorPatch? LightIndicator { get; init; }
    public ThemeLayoutPatch? Layout { get; init; }
    public BackgroundPatch? Background { get; init; }
    public WeatherCardPatch? WeatherCard { get; init; }
}

public sealed record ThemeManifest
{
    public int? SchemaVersion { get; init; }
    public string? Id { get; init; }
    public string? Name { get; init; }
    public string? Author { get; init; }
    public string? Version { get; init; }
    public string? Description { get; init; }
    public string? Base { get; init; }
    public string? Mode { get; init; }
    public string? Preview { get; init; }
    public ThemeColoursPatch? Colours { get; init; }
    public ThemeTypographyPatch? Typography { get; init; }
    public ThemeShapesPatch? Shapes { get; init; }
    public LightIndicatorPatch? LightIndicator { get; init; }
    public ThemeLayoutPatch? Layout { get; init; }
    public BackgroundPatch? Background { get; init; }
    public WeatherCardPatch? WeatherCard { get; init; }
    public IReadOnlyDictionary<string, ThemeTimePatch>? Times { get; init; }
}

public sealed record ThemeSummary(
    string Id,
    string Name,
    string Author,
    string Version,
    string Description,
    bool IsBuiltIn,
    ThemeRgba PreviewAccent,
    ThemeRgba PreviewBackground,
    ThemeRgba PreviewCard,
    ThemeRgba PreviewText,
    string PreviewBadge,
    string? PreviewImagePath);

public sealed record LoadedTheme(
    ResolvedTheme Theme,
    string? RootFolder,
    IReadOnlyList<ThemeValidationIssue> Issues)
{
    private static readonly char[] InvalidSegmentChars = ['<', '>', ':', '"', '|', '?', '*'];

    /// <summary>The theme to show at this time of day. Times the theme does not define use the main theme.</summary>
    public LoadedTheme ForTime(ThemeTime time) =>
        Theme.Times is { } times && times.TryGetValue(time, out var theme) ? this with { Theme = theme } : this;

    /// <summary>Returns the full path to a theme asset inside <see cref="RootFolder"/> (or the app folder for built-in themes), or null if unsafe or missing.</summary>
    public string? ResolveAssetPath(string? relativePath)
    {
        var root = !string.IsNullOrWhiteSpace(RootFolder)
            ? RootFolder
            : Theme.IsBuiltIn ? AppContext.BaseDirectory : null;

        if (string.IsNullOrWhiteSpace(root))
            return null;

        if (!IsSafeRelativeAssetPath(relativePath, ThemeResolver.AllowedAssetExtensions, out var normalized))
            return null;

        var fullRoot = Path.GetFullPath(root);
        var rootPrefix = EnsureTrailingSeparator(fullRoot);
        var candidate = Path.GetFullPath(Path.Combine(fullRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        if (!candidate.StartsWith(rootPrefix, comparison))
            return null;

        if (!File.Exists(candidate))
            return null;

        try
        {
            var resolvedLink = new FileInfo(candidate).ResolveLinkTarget(returnFinalTarget: true);
            if (resolvedLink is not null)
            {
                var finalPath = Path.GetFullPath(resolvedLink.FullName);
                if (!finalPath.StartsWith(rootPrefix, comparison) || !File.Exists(finalPath))
                    return null;
            }
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }

        return candidate;
    }

    public static bool IsSafeRelativeAssetPath(string? relativePath, out string normalized) =>
        IsSafeRelativeAssetPath(relativePath, ThemeResolver.AllowedAssetExtensions, out normalized);

    public static bool IsSafeRelativeAssetPath(
        string? relativePath,
        IReadOnlySet<string> allowedExtensions,
        out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(relativePath))
            return false;

        var trimmed = relativePath.Trim();
        if (trimmed.IndexOfAny(['\0', '\r', '\n', '\t']) >= 0)
            return false;

        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch))
                return false;
        }

        var unified = trimmed.Replace('\\', '/');
        if (unified.StartsWith('/') || unified.StartsWith('~') || unified.Contains(':'))
            return false;

        var segments = unified.Split('/');
        if (segments.Length == 0)
            return false;

        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i];
            if (seg.Length == 0 || seg is "." or "..")
                return false;
            if (seg.EndsWith(' ') || seg.EndsWith('.'))
                return false;
            if (seg.IndexOfAny(InvalidSegmentChars) >= 0)
                return false;
        }

        var ext = Path.GetExtension(segments[^1]);
        if (string.IsNullOrEmpty(ext) || !allowedExtensions.Contains(ext))
            return false;

        normalized = string.Join('/', segments);
        return true;
    }

    private static string EnsureTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;
}
