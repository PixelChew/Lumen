using System.Security.Cryptography;
using Lumen.Core;
using Lumen.Core.Theming;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;
using FontWeight = Windows.UI.Text.FontWeight;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: mutates live WinUI 3 application and control resources, font families and accent colours so themes repaint immediately.
/// </summary>
internal static class ThemeResourceApplier
{
    private const string DefaultDisplayFont = "Segoe UI Variable Display";

    private sealed class DictionarySnapshot
    {
        public Dictionary<string, Color> BrushColours { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, (bool Existed, object? Value)> Values { get; } = new(StringComparer.Ordinal);
    }

    private static readonly ElementNotes<ResourceDictionary, DictionarySnapshot> Snapshots = new("Resources");
    private static bool _hasAppliedCustom;
    private const string FontFolder = "ThemeFonts";
    private static readonly Dictionary<string, string> FontFiles = new(StringComparer.OrdinalIgnoreCase);

    // Everything Windows draws on top of the accent. Each is named, because they do not follow the shared brushes.
    private static readonly string[] AccentTextKeys =
    [
        "TextOnAccentFillColorPrimaryBrush",
        "AccentButtonForeground", "AccentButtonForegroundPointerOver",
        "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPointerOver",
        "ToggleSwitchKnobFillOn", "ToggleSwitchKnobFillOnPointerOver", "ToggleSwitchKnobFillOnPressed",
        "CheckBoxCheckGlyphForegroundChecked", "CheckBoxCheckGlyphForegroundCheckedPointerOver",
    ];

    private static readonly string[] AccentTextPressedKeys =
        ["TextOnAccentFillColorSecondaryBrush", "AccentButtonForegroundPressed", "ToggleButtonForegroundCheckedPressed", "CheckBoxCheckGlyphForegroundCheckedPressed"];

    public static Color ToColor(ThemeRgba rgba) => Color.FromArgb(rgba.A, rgba.R, rgba.G, rgba.B);

    public static FontWeight ToFontWeight(ThemeFontWeight weight) => weight switch
    {
        ThemeFontWeight.Light => FontWeights.Light,
        ThemeFontWeight.Normal => FontWeights.Normal,
        ThemeFontWeight.Medium => FontWeights.Medium,
        ThemeFontWeight.SemiBold => FontWeights.SemiBold,
        ThemeFontWeight.Bold => FontWeights.Bold,
        _ => FontWeights.SemiBold,
    };

    /// <summary>
    /// Windows only loads a font file from inside the app's own folder, so a theme's font is copied there first.
    /// The name comes from what is in the file, so the same font is copied once and a changed one is never mistaken for it.
    /// </summary>
    private static string? UseFontFile(string path)
    {
        if (FontFiles.TryGetValue(path, out var known)) return known;
        try
        {
            var bytes = File.ReadAllBytes(path);
            var name = Convert.ToHexString(SHA256.HashData(bytes))[..16] + Path.GetExtension(path).ToLowerInvariant();
            var folder = Path.Combine(AppContext.BaseDirectory, FontFolder);
            var copy = Path.Combine(folder, name);
            if (!File.Exists(copy) || new FileInfo(copy).Length != bytes.Length)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(copy, bytes);
            }
            return FontFiles[path] = $"ms-appx:///{FontFolder}/{name}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Theming", "Could not use a theme's font", ex);
            return null;
        }
    }

    public static FontFamily ResolveFontFamily(LoadedTheme loaded, string? fontSpec, string fallbackFamily = DefaultDisplayFont)
    {
        if (string.IsNullOrWhiteSpace(fontSpec))
            return new FontFamily(fallbackFamily);

        var trimmed = fontSpec.Trim();
        var hashIndex = trimmed.IndexOf('#');
        var filePart = hashIndex >= 0 ? trimmed[..hashIndex] : trimmed;
        var familyPart = hashIndex >= 0 ? trimmed[(hashIndex + 1)..].Trim() : null;
        var looksLikeAsset = filePart.Contains('/') || filePart.Contains('\\') ||
            filePart.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
            filePart.EndsWith(".otf", StringComparison.OrdinalIgnoreCase);

        if (looksLikeAsset)
        {
            var resolved = loaded.ResolveAssetPath(filePart);
            if (resolved is null)
                return new FontFamily(fallbackFamily);

            return new FontFamily(UseFontFile(resolved) is { } usable && !string.IsNullOrWhiteSpace(familyPart)
                ? $"{usable}#{familyPart}" : fallbackFamily);
        }

        return new FontFamily(trimmed);
    }

    /// <summary>
    /// Applies the theme to Application.Current.Resources and Root.RequestedTheme, with a zero-touch fast path for Default.
    /// Runs <paramref name="beforeThemeCycle"/> before toggling RequestedTheme so merged element dictionaries update first.
    /// </summary>
    public static void Apply(LoadedTheme loaded, FrameworkElement root, Action? beforeThemeCycle = null)
    {
        var theme = loaded.Theme;
        var isDefault = string.Equals(theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase);
        if (isDefault && !_hasAppliedCustom)
            return;

        var resources = Application.Current.Resources;
        if (isDefault)
        {
            RestoreDictionary(resources);
            beforeThemeCycle?.Invoke();
            _hasAppliedCustom = false;
            RefreshRequestedTheme(root, ElementTheme.Dark);
            return;
        }

        _hasAppliedCustom = true;
        ApplyToDictionary(resources, loaded);
        beforeThemeCycle?.Invoke();

        var targetTheme = theme.Mode == ThemeMode.Light ? ElementTheme.Light : ElementTheme.Dark;
        RefreshRequestedTheme(root, targetTheme);
    }

    /// <summary>
    /// Applies slider sizes and colours to a control's own resources, where they win over the merged BrightnessSlider.xaml.
    /// Nothing is ever added to a dictionary that has a Source. Windows refuses that, and the error closes the app.
    /// </summary>
    public static void ApplyToElementResources(FrameworkElement element, LoadedTheme loaded)
    {
        var isDefault = string.Equals(loaded.Theme.Id, BuiltInThemes.DefaultId, StringComparison.OrdinalIgnoreCase);
        if (isDefault && !_hasAppliedCustom)
            return;

        if (isDefault)
            RestoreDictionary(element.Resources);
        else
            ApplySliderAndBrushValues(element.Resources, loaded.Theme, includeGlobalValues: false);
    }

    private static void ApplyToDictionary(ResourceDictionary resources, LoadedTheme loaded)
    {
        var theme = loaded.Theme;
        var c = theme.Colours;
        var snapshot = Snapshots.GetValue(resources, static _ => new DictionarySnapshot());

        // Mutate existing SolidColorBrush instances in place so live {StaticResource} consumers repaint immediately.
        SetBrushColour(resources, snapshot, "CardBrush", c.Card);
        SetBrushColour(resources, snapshot, "OffBrush", c.CardOff);
        SetBrushColour(resources, snapshot, "ProblemBrush", c.CardProblem);
        SetBrushColour(resources, snapshot, "RowBrush", c.Row);
        SetBrushColour(resources, snapshot, "CardStrokeBrush", c.CardStroke);
        SetBrushColour(resources, snapshot, "QuietTextBrush", c.TextQuiet);
        SetBrushColour(resources, snapshot, "WarningTextBrush", c.Warning);
        SetBrushColour(resources, snapshot, "WindowBackgroundBrush", c.WindowBackground);
        SetBrushColour(resources, snapshot, "PrimaryTextBrush", c.TextPrimary);
        SetBrushColour(resources, snapshot, "DangerTextBrush", c.Danger);
        SetBrushColour(resources, snapshot, "PositiveTextBrush", c.Positive);
        SetBrushColour(resources, snapshot, "SubtleFillBrush", c.SubtleFill);
        SetBrushColour(resources, snapshot, "ButtonFillBrush", c.ButtonFill);
        SetBrushColour(resources, snapshot, "ChipBackgroundBrush", c.ChipBackground);
        SetBrushColour(resources, snapshot, "PanelBackgroundBrush", c.PanelBackground);
        SetBrushColour(resources, snapshot, "PanelStrokeBrush", c.PanelStroke);
        SetBrushColour(resources, snapshot, "PanelDividerBrush", c.PanelDivider);
        SetBrushColour(resources, snapshot, "EditOutlineBrush", c.EditOutline);
        SetBrushColour(resources, snapshot, "DimOverlayBrush", c.DimOverlay);
        SetBrushColour(resources, snapshot, "SkeletonBrush", c.Skeleton);

        ApplySliderAndBrushValues(resources, theme, includeGlobalValues: true);

        var accent = ToColor(c.Accent);
        SetValue(resources, snapshot, "SystemAccentColor", accent);
        SetValue(resources, snapshot, "SystemAccentColorLight1", ShiftBrightness(accent, 0.14));
        SetValue(resources, snapshot, "SystemAccentColorLight2", accent);
        SetValue(resources, snapshot, "SystemAccentColorDark1", c.CardMode == ThemeMode.Light ? accent : ShiftBrightness(accent, -0.14));
        SetValue(resources, snapshot, "SystemAccentColorDark2", ShiftBrightness(accent, -0.28));

        if (resources.TryGetValue("AccentFillColorDefaultBrush", out var existingAccent) && existingAccent is SolidColorBrush)
        {
            if (!snapshot.Values.ContainsKey("AccentFillColorDefaultBrush"))
                snapshot.Values["AccentFillColorDefaultBrush"] = (true, existingAccent);
            resources["AccentFillColorDefaultBrush"] = new SolidColorBrush(accent);
        }
        else
        {
            SetValue(resources, snapshot, "AccentFillColorDefaultBrush", new SolidColorBrush(accent));
        }

        SetAccentText(resources, snapshot, AccentTextKeys, c.AccentText);
        SetAccentText(resources, snapshot, AccentTextPressedKeys, c.AccentText is { } text ? text with { A = (byte)(text.A * 0.75) } : null);

        var s = theme.Shapes;
        SetValue(resources, snapshot, "CardCornerRadius", new CornerRadius(s.CardCornerRadius));
        SetValue(resources, snapshot, "RowCornerRadius", new CornerRadius(s.RowCornerRadius));
        SetValue(resources, snapshot, "ControlCornerRadius", new CornerRadius(s.ControlCornerRadius));
        SetValue(resources, snapshot, "PillCornerRadius", new CornerRadius(s.PillCornerRadius));
        SetValue(resources, snapshot, "SmallCornerRadius", new CornerRadius(s.SmallCornerRadius));

        var displayFont = ResolveFontFamily(loaded, theme.Typography.DisplayFont, DefaultDisplayFont);
        SetValue(resources, snapshot, "DisplayFontFamily", displayFont);
    }

    private static void ApplySliderAndBrushValues(ResourceDictionary resources, ResolvedTheme theme, bool includeGlobalValues)
    {
        var hasSlider = includeGlobalValues
            || resources.ContainsKey("SliderTrackFill")
            || resources.ContainsKey("SliderTrackThemeHeight");
        if (!hasSlider)
            return;

        var snapshot = Snapshots.GetValue(resources, static _ => new DictionarySnapshot());
        var c = theme.Colours;
        var s = theme.Shapes;
        var innerThumb = Math.Round(s.SliderThumbSize * 0.6);

        if (resources.ContainsKey("SliderTrackFill") || includeGlobalValues)
            SetBrushColour(resources, snapshot, "SliderTrackFill", c.SliderTrack);
        if (resources.ContainsKey("SliderTrackFillPointerOver") || includeGlobalValues)
            SetBrushColour(resources, snapshot, "SliderTrackFillPointerOver", c.SliderTrack);
        if (resources.ContainsKey("SliderTrackFillPressed") || includeGlobalValues)
            SetBrushColour(resources, snapshot, "SliderTrackFillPressed", c.SliderTrack);
        if (resources.ContainsKey("SliderTrackFillDisabled") || includeGlobalValues)
            SetBrushColour(resources, snapshot, "SliderTrackFillDisabled", c.SliderTrackDisabled);

        Set("SliderTrackThemeHeight", s.SliderTrackThickness);
        Set("SliderHorizontalThumbWidth", s.SliderThumbSize);
        Set("SliderHorizontalThumbHeight", s.SliderThumbSize);
        Set("SliderVerticalThumbWidth", s.SliderThumbSize);
        Set("SliderVerticalThumbHeight", s.SliderThumbSize);
        Set("SliderInnerThumbWidth", innerThumb);
        Set("SliderInnerThumbHeight", innerThumb);
        Set("SliderThumbCornerRadius", new CornerRadius(s.SliderThumbSize / 2.0));
        Set("SliderTrackCornerRadius", new CornerRadius(s.SliderCornerRadius));

        void Set(string key, object value)
        {
            // A control's originals stay in the merged file, so going back only takes these away again.
            if (!includeGlobalValues) snapshot.Values.TryAdd(key, (false, null));
            SetValue(resources, snapshot, key, value);
        }
    }

    /// <summary>Windows picks these for itself unless the theme says, so with no colour they are taken away again.</summary>
    private static void SetAccentText(ResourceDictionary resources, DictionarySnapshot snapshot, string[] keys, ThemeRgba? colour)
    {
        if (colour is not { } text)
        {
            foreach (var key in keys)
            {
                if (snapshot.Values.Remove(key)) resources.Remove(key);
            }
            return;
        }

        var brush = new SolidColorBrush(ToColor(text));
        foreach (var key in keys)
        {
            snapshot.Values.TryAdd(key, (false, null));
            resources[key] = brush;
        }
    }

    private static Color ShiftBrightness(Color color, double delta)
    {
        static byte Adjust(byte channel, double amount)
        {
            var value = amount >= 0
                ? channel + (255 - channel) * amount
                : channel * (1 + amount);
            return (byte)Math.Clamp(Math.Round(value), 0, 255);
        }

        return Color.FromArgb(color.A, Adjust(color.R, delta), Adjust(color.G, delta), Adjust(color.B, delta));
    }

    private static void SetBrushColour(ResourceDictionary resources, DictionarySnapshot snapshot, string key, ThemeRgba rgba)
    {
        var color = ToColor(rgba);
        if (resources.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
        {
            if (!snapshot.BrushColours.ContainsKey(key))
                snapshot.BrushColours[key] = brush.Color;
            brush.Color = color;
            return;
        }

        SetValue(resources, snapshot, key, new SolidColorBrush(color));
    }

    private static void SetValue(ResourceDictionary resources, DictionarySnapshot snapshot, string key, object value)
    {
        if (!snapshot.Values.ContainsKey(key))
        {
            var existed = resources.TryGetValue(key, out var oldValue);
            snapshot.Values[key] = (existed, oldValue);
        }

        resources[key] = value;
    }

    private static void RestoreDictionary(ResourceDictionary resources)
    {
        if (!Snapshots.TryGetValue(resources, out var snapshot))
            return;

        foreach (var (key, color) in snapshot.BrushColours)
        {
            if (resources.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
                brush.Color = color;
        }

        foreach (var (key, (existed, value)) in snapshot.Values)
        {
            if (existed)
                resources[key] = value!;
            else
                resources.Remove(key);
        }

        snapshot.BrushColours.Clear();
        snapshot.Values.Clear();
    }

    private static void RefreshRequestedTheme(FrameworkElement root, ElementTheme target)
    {
        if (root.RequestedTheme == target)
            root.RequestedTheme = target == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;

        root.RequestedTheme = target;
    }
}

/// <summary>
/// Windows-only feature: keeps one native WinUI 3 button in a theme's colours while it rests, is touched, is pressed and is off.
/// The brushes stay the same and only their colours change, so a button repaints at once.
/// </summary>
internal sealed class ButtonPaint(Button button)
{
    private readonly SolidColorBrush _fill = new(), _fillOver = new(), _fillPressed = new(), _fillOff = new();
    private readonly SolidColorBrush _text = new(), _textPressed = new(), _textOff = new();
    private object? _ownBackground, _ownForeground;
    private bool _isOn;

    public void Set(Color fill, Color text)
    {
        _fill.Color = fill;
        _fillOver.Color = Mix(fill, text, 0.08);
        _fillPressed.Color = Mix(fill, text, 0.16);
        _fillOff.Color = Fade(fill, 0.5);
        _text.Color = text;
        _textPressed.Color = Fade(text, 0.8);
        _textOff.Color = Fade(text, 0.5);
        if (_isOn) return;

        _isOn = true;
        _ownBackground = button.ReadLocalValue(Control.BackgroundProperty);
        _ownForeground = button.ReadLocalValue(Control.ForegroundProperty);
        foreach (var (key, brush) in Brushes()) button.Resources[key] = brush;
        button.Background = _fill;
        button.Foreground = _text;
        LookUpAgain();
    }

    public void Clear()
    {
        if (!_isOn) return;
        _isOn = false;
        foreach (var (key, _) in Brushes()) button.Resources.Remove(key);
        PutBack(Control.BackgroundProperty, _ownBackground);
        PutBack(Control.ForegroundProperty, _ownForeground);
        LookUpAgain();
    }

    private (string Key, SolidColorBrush Brush)[] Brushes() =>
    [
        ("ButtonBackground", _fill), ("ButtonBackgroundPointerOver", _fillOver), ("ButtonBackgroundPressed", _fillPressed), ("ButtonBackgroundDisabled", _fillOff),
        ("ButtonForeground", _text), ("ButtonForegroundPointerOver", _text), ("ButtonForegroundPressed", _textPressed), ("ButtonForegroundDisabled", _textOff),
    ];

    private void PutBack(DependencyProperty property, object? value)
    {
        if (value is null || value == DependencyProperty.UnsetValue) button.ClearValue(property);
        else button.SetValue(property, value);
    }

    /// <summary>Windows only looks its theme resources up again when the light or dark setting changes.</summary>
    private void LookUpAgain()
    {
        var own = button.RequestedTheme;
        button.RequestedTheme = button.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        button.RequestedTheme = own;
    }

    private static Color Fade(Color colour, double by) => Color.FromArgb((byte)Math.Round(colour.A * by), colour.R, colour.G, colour.B);

    private static Color Mix(Color from, Color to, double by)
    {
        byte At(byte a, byte b) => (byte)Math.Round(a + (b - a) * by);
        return Color.FromArgb(At(from.A, to.A), At(from.R, to.R), At(from.G, to.G), At(from.B, to.B));
    }
}

/// <summary>Windows-only feature: colours a native room power button and its icon for on and off.</summary>
internal static class PowerButtonLook
{
    public static void Show(
        Button button, FontIcon icon, ref ButtonPaint? paint, bool isOn, ElementTheme theme,
        Brush? on, Brush? onText, Brush? off, Brush? offText)
    {
        var (fill, text) = isOn ? (on, onText) : (off, offText);
        if (on is null && onText is null && off is null && offText is null)
        {
            paint?.Clear();
        }
        else
        {
            paint ??= new ButtonPaint(button);
            paint.Set(
                ((fill ?? Application.Current.Resources["CardBrush"]) as SolidColorBrush)?.Color ?? default,
                (text as SolidColorBrush)?.Color ?? Ui.Ink(theme));
        }

        // The accent would vanish on a button filled with it, so there the icon follows the text.
        if (text is not null) icon.Foreground = text;
        else if (fill is not null) icon.Foreground = new SolidColorBrush(Ui.Ink(theme));
        else icon.Foreground = Ui.Power(isOn, theme);
    }
}
