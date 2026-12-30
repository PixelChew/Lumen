using Lumen.Core;
using Lumen.Presentation;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Screens;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;

namespace Lumen.App;

/// <summary>Small helpers called straight from compiled bindings.</summary>
public static class Ui
{
    public static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
    public static Visibility Hide(bool value) => value ? Visibility.Collapsed : Visibility.Visible;
    public static bool Not(bool value) => !value;
    public static double Seen(bool isShown) => isShown ? 1 : 0;

    public static SolidColorBrush Brush(Rgb c) => new(Color.FromArgb(255, c.R, c.G, c.B));

    // Real lists, because Native AOT cannot hand the compiler's own read only lists to a control.
    public static List<Swatch> Swatches(IReadOnlyList<Swatch> items) => new(items);
    public static List<HourViewModel> Hours(IReadOnlyList<HourViewModel> items) => new(items);
    public static List<DayViewModel> Days(IReadOnlyList<DayViewModel> items) => new(items);
    public static List<LightChoice> Choices(IReadOnlyList<LightChoice> items) => new(items);

    /// <summary>Daylight runs from the coolest white to the warmest, so it reads as both.</summary>
    public static Brush SwatchFill(bool isDaylight, Rgb colour)
    {
        if (!isDaylight) return Brush(colour);
        static GradientStop Stop(Rgb c, double at) => new() { Color = Color.FromArgb(255, c.R, c.G, c.B), Offset = at };
        var fill = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 1) };
        fill.GradientStops.Add(Stop(Palette.Whites[^1], 0.15));
        fill.GradientStops.Add(Stop(Palette.Whites[0], 0.85));
        return fill;
    }

    public static Visibility ShowBoth(bool first, bool second) => Show(first && second);

    public static List<RoutineIcon> Icons(IReadOnlyList<RoutineIcon> items) => new(items);
    public static List<RoutineLightChoice> RoutineLights(IReadOnlyList<RoutineLightChoice> items) => new(items);
    public static List<LightAppearance> Discs(IReadOnlyList<LightAppearance> items) => new(items);

    public static SolidColorBrush Bulb(bool isOn, Rgb colour) => isOn ? Brush(colour) : new(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
    public static SolidColorBrush DiscFill(bool isOn, Rgb colour, double strength) =>
        isOn ? new(Color.FromArgb((byte)Math.Round(255 * Math.Clamp(strength, 0, 1)), colour.R, colour.G, colour.B)) : new(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));

    // ---- Tiles ----

    /// <summary>The mark on a solid swatch. A light's own icon is drawn by LightIcon.</summary>
    public static SolidColorBrush Glyph(Rgb colour) => colour.IsLight ? new(Colors.Black) : new(Colors.White);

    /// <summary>The same mark, faint while the light is off.</summary>
    public static SolidColorBrush Glyph(bool isOn, Rgb colour) => isOn ? Glyph(colour) : new(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));

    /// <summary>A power icon has colour only while what it switches is on.</summary>
    public static Brush Power(bool isOn, ElementTheme theme) => isOn ? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"] : new SolidColorBrush(Ink(theme));

    /// <summary>White, or near black where a theme makes the surface light.</summary>
    public static Color Ink(ElementTheme theme) => theme == ElementTheme.Light ? Color.FromArgb(0xE4, 0, 0, 0) : Colors.White;

    public static double NameOpacity(bool isOn, bool hasProblem) => hasProblem ? 0.5 : isOn ? 1 : 0.78;

    // ---- Wi-Fi and battery ----

    public static string WifiGlyph(WifiLevel level) => level switch
    {
        WifiLevel.Strong => "\uE701",
        WifiLevel.Medium => "\uE873",
        WifiLevel.Weak => "\uE872",
        _ => "",
    };

    public static Visibility IsDisconnected(WifiLevel level) => Show(level == WifiLevel.Disconnected);

    public static string BatteryGlyph(int percent) =>
        percent >= 95 ? "\uE83F" : ((char)(0xE850 + Math.Clamp((percent + 5) / 10, 0, 9))).ToString();

    public static Visibility HasBattery(BatteryLevel level) => Show(level != BatteryLevel.None);
    public static Visibility IsCharging(BatteryLevel level) => Show(level == BatteryLevel.Charging);

    /// <summary>The fill. While charging it is green, inside a white outline.</summary>
    public static SolidColorBrush BatteryFill(BatteryLevel level) => level == BatteryLevel.Charging
        ? new(Color.FromArgb(255, 0x6C, 0xCB, 0x5F)) : BatteryText(level);

    // The shared brush, so a new theme repaints it at once.
    public static SolidColorBrush BatteryText(BatteryLevel level) => level switch
    {
        BatteryLevel.Low => new(Color.FromArgb(255, 0xFC, 0xE1, 0x00)),
        BatteryLevel.VeryLow => new(Color.FromArgb(255, 0xFF, 0x7B, 0x7B)),
        _ => (SolidColorBrush)Application.Current.Resources["PrimaryTextBrush"],
    };

    /// <summary>The same on a card, which can be light while the page is dark.</summary>
    public static SolidColorBrush BatteryInk(BatteryLevel level, ElementTheme card) => level switch
    {
        BatteryLevel.Low when card == ElementTheme.Light => (SolidColorBrush)Application.Current.Resources["WarningTextBrush"],
        BatteryLevel.Low or BatteryLevel.VeryLow => BatteryText(level),
        _ => new(Ink(card)),
    };

    public static InfoBarSeverity Severity(BatteryLevel level) =>
        level == BatteryLevel.VeryLow ? InfoBarSeverity.Error : InfoBarSeverity.Warning;

    /// <summary>Dark text on the yellow bar, white text on the red one.</summary>
    public static ElementTheme WarningTheme(BatteryLevel level) =>
        level == BatteryLevel.VeryLow ? ElementTheme.Dark : ElementTheme.Light;

    // ---- Weather ----

    /// <summary>Only the sun, moon and cloud come from the Windows icon font. SkyIcon adds the rest.</summary>
    public static string SkyGlyph(Sky sky, bool isNight) => sky != Sky.Clear ? "\uE753" : isNight ? "\uE708" : "\uE706";
}
