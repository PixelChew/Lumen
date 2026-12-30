namespace Lumen.Core.Theming;

/// <summary>The theme shipped with Lumen: Default, the approved look. It is part of the app, so it is always there to go back to.</summary>
public static class BuiltInThemes
{
    public const string DefaultId = "default";

    /// <summary>Matches Lumen's original XAML and code constants exactly.</summary>
    public static ResolvedTheme Default { get; } = new(
        Id: DefaultId,
        Name: "Default",
        Author: "Lumen",
        Version: "1.0.0",
        Description: "Dynamic sky that follows time and weather",
        BaseId: null,
        IsBuiltIn: true,
        Mode: ThemeMode.Dark,
        Colours: new ThemeColours(
            Accent: new ThemeRgba(0xFF, 0x60, 0xCD, 0xFF),
            WindowBackground: new ThemeRgba(0xFF, 0x3F, 0x3A, 0x52),
            Card: new ThemeRgba(0x17, 0x00, 0x00, 0x00),
            CardOff: new ThemeRgba(0x48, 0x00, 0x00, 0x00),
            CardProblem: new ThemeRgba(0x7C, 0x00, 0x00, 0x00),
            Row: new ThemeRgba(0x0D, 0xFF, 0xFF, 0xFF),
            CardStroke: new ThemeRgba(0x12, 0xFF, 0xFF, 0xFF),
            CardStrokeThickness: 1.0,
            TextPrimary: new ThemeRgba(0xFF, 0xFF, 0xFF, 0xFF),
            TextQuiet: new ThemeRgba(0xCC, 0xFF, 0xFF, 0xFF),
            Warning: new ThemeRgba(0xFF, 0xF4, 0xCB, 0x5B),
            Danger: new ThemeRgba(0xFF, 0xFF, 0x7B, 0x7B),
            Positive: new ThemeRgba(0xFF, 0x6C, 0xCB, 0x5F),
            EditOutline: new ThemeRgba(0x80, 0xFF, 0xFF, 0xFF),
            PanelBackground: new ThemeRgba(0xFF, 0x2A, 0x2A, 0x34),
            PanelStroke: new ThemeRgba(0x40, 0xFF, 0xFF, 0xFF),
            PanelDivider: new ThemeRgba(0x26, 0xFF, 0xFF, 0xFF),
            ChipBackground: new ThemeRgba(0xFF, 0x21, 0x24, 0x3C),
            SubtleFill: new ThemeRgba(0x1A, 0xFF, 0xFF, 0xFF),
            ButtonFill: new ThemeRgba(0x1F, 0xFF, 0xFF, 0xFF),
            SliderTrack: new ThemeRgba(0x38, 0xFF, 0xFF, 0xFF),
            SliderTrackDisabled: new ThemeRgba(0x18, 0xFF, 0xFF, 0xFF),
            DimOverlay: new ThemeRgba(0x73, 0x00, 0x00, 0x00),
            Skeleton: new ThemeRgba(0x33, 0xFF, 0xFF, 0xFF),
            SidebarMaterial: SurfaceMaterial.Acrylic,
            SidebarTint: new ThemeRgba(0xFF, 0x00, 0x00, 0x00),
            SidebarTintOpacity: 0.1,
            SidebarLuminosityOpacity: 0.0,
            SidebarFallback: new ThemeRgba(0xFF, 0x80, 0x50, 0x5A),
            SidebarGradientEnd: null,
            CardMaterial: CardMaterial.Solid),
        Typography: new ThemeTypography(
            DisplayFont: "Segoe UI Variable Display",
            BodyFont: "",
            MonoFont: "",
            TitleScale: 1.0,
            BodyScale: 1.0,
            TitleWeight: ThemeFontWeight.SemiBold,
            LetterSpacing: 0.0),
        Shapes: new ThemeShapes(
            CardCornerRadius: 8.0,
            RowCornerRadius: 4.0,
            ControlCornerRadius: 8.0,
            PillCornerRadius: 16.0,
            SmallCornerRadius: 6.0,
            SliderTrackThickness: 24.0,
            SliderThumbSize: 40.0,
            SliderCornerRadius: 12.0),
        LightIndicator: new LightIndicatorStyle(
            Shape: LightIndicatorShape.Circle,
            CornerRadius: null,
            CustomPath: null,
            Glyph: "\uEA80",
            GlyphPath: null,
            GlyphScale: 1.0,
            OffFill: new ThemeRgba(0x2E, 0xFF, 0xFF, 0xFF),
            OffGlyph: new ThemeRgba(0x80, 0xFF, 0xFF, 0xFF),
            GlowStrength: 0.0,
            BorderThickness: 0.0,
            BorderColour: null,
            BorderUsesLightColour: false),
        Layout: new ThemeLayout(
            Sidebar: new SidebarLayout(
                Position: SidebarPosition.Left,
                Width: 280.0,
                BarHeight: 112.0,
                Margin: 32.0,
                Scope: SidebarScope.AllExceptSystem),
            StatusStrip: new StatusStripLayout(
                Position: StatusStripPosition.Top,
                Height: 48.0,
                ShowBrand: true),
            Navigation: new NavigationLayout(
                Mode: NavigationMode.FlipHorizontal,
                PagerPosition: PagerPosition.TopRight,
                ShowPagerArrows: true),
            Home: new HomeLayoutTheme(
                HeaderVisible: true,
                GreetingAlignment: HorizontalAlign.Left,
                ContentPadding: 32.0),
            Music: new MusicLayout(
                AllowAlbumGlow: true),
            Motion: new MotionSettings(
                PageTransition: PageTransitionKind.Slide,
                Speed: 1.0,
                EnablePanelSlides: true)),
        Background: new BackgroundDefinition(
            Kind: BackgroundKind.WeatherMesh,
            Colour: new ThemeRgba(0xFF, 0x3F, 0x3A, 0x52),
            Angle: 135.0,
            CenterX: 0.5,
            CenterY: 0.5,
            Stops: [],
            MeshPools: [],
            WeatherPalettes: new Dictionary<string, IReadOnlyList<ThemeRgba>>(StringComparer.OrdinalIgnoreCase),
            Image: null,
            TimeImages: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            ImageStretch: ImageStretchMode.UniformToFill,
            Orbs: [],
            Keyframes: [],
            CycleSeconds: 24.0,
            ParticleCount: 12,
            ParticleColour: new ThemeRgba(0x33, 0xFF, 0xFF, 0xFF),
            ScrimColour: null,
            FollowsWeather: true),
        WeatherCard: new WeatherCardTheme(WeatherCardStyleKind.Scene));

    public static IReadOnlyList<ResolvedTheme> All { get; } = [Default];

    public static ResolvedTheme? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        var key = id.Trim();
        foreach (var theme in All)
        {
            if (string.Equals(theme.Id, key, StringComparison.OrdinalIgnoreCase))
                return theme;
        }

        return null;
    }

    public static ThemeSummary Summarize(ResolvedTheme theme, string? rootFolder = null)
    {
        ArgumentNullException.ThrowIfNull(theme);

        string? previewPath = null;
        if (!string.IsNullOrWhiteSpace(theme.Preview))
        {
            previewPath = new LoadedTheme(theme, rootFolder, []).ResolveAssetPath(theme.Preview);
        }

        var badge = BuildBadge(theme);
        return new ThemeSummary(
            Id: theme.Id,
            Name: theme.Name,
            Author: theme.Author,
            Version: theme.Version,
            Description: theme.Description,
            IsBuiltIn: theme.IsBuiltIn,
            PreviewAccent: theme.Colours.Accent,
            PreviewBackground: theme.Colours.WindowBackground,
            PreviewCard: theme.Colours.Card,
            PreviewText: theme.Colours.TextPrimary,
            PreviewBadge: badge,
            PreviewImagePath: previewPath);
    }

    private static string BuildBadge(ResolvedTheme theme)
    {
        if (string.Equals(theme.Id, DefaultId, StringComparison.OrdinalIgnoreCase))
            return "Default";

        var look = theme.Background.Kind switch
        {
            BackgroundKind.AnimatedOrbs or BackgroundKind.AnimatedGradient or BackgroundKind.AnimatedParticles => "Animated",
            BackgroundKind.AnimatedAurora => "Aurora",
            BackgroundKind.Solid => "Flat",
            BackgroundKind.Image => "Photo",
            BackgroundKind.LinearGradient or BackgroundKind.RadialGradient or BackgroundKind.Mesh => "Gradient",
            _ => "Weather sky",
        };

        var nav = theme.Layout.Navigation.Mode switch
        {
            NavigationMode.TabBarBottom => "Bottom tabs",
            NavigationMode.TabBarTop => "Top tabs",
            NavigationMode.DockBottom => "Bottom dock",
            NavigationMode.DockLeft => "Left dock",
            _ => theme.Layout.Sidebar.Position switch
            {
                SidebarPosition.Right => "Right rail",
                SidebarPosition.Hidden => "Full width",
                SidebarPosition.Top => "Top bar",
                SidebarPosition.Bottom => "Bottom bar",
                _ => "Left rail",
            },
        };

        return $"{look} · {nav}";
    }
}
