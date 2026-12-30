using Lumen.App.Theming;
using Lumen.Core.Theming;
using Lumen.Presentation.Lights;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Color = Windows.UI.Color;

namespace Lumen.App.Controls;

/// <summary>
/// The round bulb icon for one light. The disc takes the light's colour and gets fainter as the light dims,
/// inside a rim of the full colour, so a dim light never reads as one that is off.
/// </summary>
public sealed partial class LightIcon : Grid
{
    private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(150);

    private readonly Border _disc = new() { BackgroundTransition = new BrushTransition { Duration = Fade } };
    private readonly Ellipse _rim = new() { StrokeThickness = 2, Opacity = 0, OpacityTransition = new ScalarTransition { Duration = Fade } };
    private readonly FontIcon _bulb = new() { Glyph = "\uEA80" };
    private LightAppearance _look = LightAppearance.Off;
    // A theme's own shape, mark or artwork, and glow, which stand in for the disc, rim and bulb.
    private LightIndicatorStyle? _indicator;
    private Shape? _shape;
    private FrameworkElement? _mark;
    private FrameworkElement? _artwork;
    private bool _isArtworkOn;
    private Ellipse? _glow;

    public LightIcon()
    {
        Children.Add(_disc);
        Children.Add(_rim);
        Children.Add(_bulb);
        SizeChanged += (_, e) =>
        {
            _disc.CornerRadius = new CornerRadius(e.NewSize.Width / 2);
            if (_indicator is not null) Build();
        };
        // The theme may have changed by the time this is shown again, so it is asked for again then.
        Unloaded += (_, _) => Indicator = null;
        Draw();
    }

    public LightAppearance Look
    {
        get => _look;
        set
        {
            if (value is null || value == _look) return;
            _look = value;
            Draw();
        }
    }

    /// <summary>How the theme draws lights. Null for Lumen's own round icon.</summary>
    internal LightIndicatorStyle? Indicator
    {
        get => _indicator;
        set
        {
            if (Equals(value, _indicator)) return;
            _indicator = value;
            Build();
        }
    }

    public double GlyphSize { get => _bulb.FontSize; set => _bulb.FontSize = value; }

    private void Draw()
    {
        var colour = Color.FromArgb(255, _look.Colour.R, _look.Colour.G, _look.Colour.B);
        // The strength goes into the colour itself, so turning off fades in one go with no bright flash on the way.
        var fill = _look.IsOn ? Color.FromArgb((byte)Math.Round(255 * _look.Strength), colour.R, colour.G, colour.B) : Color.FromArgb(0x2E, 255, 255, 255);
        _disc.Background = new SolidColorBrush(fill);
        if (_look.IsOn) _rim.Stroke = new SolidColorBrush(colour);
        _rim.Opacity = _look.IsOn ? 1 : 0;
        _bulb.Foreground = new SolidColorBrush(!_look.IsOn ? Color.FromArgb(0x80, 255, 255, 255) : _look.HasDarkGlyph ? Colors.Black : Colors.White);
        if (_indicator is { } style) DrawIndicator(style, colour, fill);
    }

    private void Build()
    {
        foreach (var old in new UIElement?[] { _glow, _shape, _mark, _artwork })
        {
            if (old is not null) Children.Remove(old);
        }
        (_glow, _shape, _mark, _artwork) = (null, null, null, null);
        // Until it has a size there is nothing to fit the shape to, so the round icon stays.
        var isThemed = _indicator is not null && ActualWidth > 0;
        _disc.Visibility = _rim.Visibility = _bulb.Visibility = Ui.Show(!isThemed);
        if (!isThemed || _indicator is not { } style) return;

        var size = ActualWidth;
        if (style.GlowStrength > 0.001)
        {
            _glow = new Ellipse { Width = size * 1.48, Height = size * 1.48, Margin = new Thickness(-size * 0.24), IsHitTestVisible = false };
            Children.Add(_glow);
        }
        _shape = LightIndicatorStyler.BuildShape(style, size) as Shape;
        if (_shape is not null) Children.Add(_shape);
        _isArtworkOn = _look.IsOn;
        _artwork = LightIndicatorStyler.BuildArtwork(style, size, _isArtworkOn);
        _mark = _artwork is null ? LightIndicatorStyler.ApplyGlyph(style, size) : null;
        if ((_artwork ?? _mark) is { } top) Children.Add(top);
        Draw();
    }

    /// <summary>A lit light always shows its real colour, fainter as it dims. A theme only colours one that is off.</summary>
    private void DrawIndicator(LightIndicatorStyle style, Color colour, Color fill)
    {
        if (_shape is not null)
        {
            _shape.Fill = new SolidColorBrush(_look.IsOn ? fill : ThemeResourceApplier.ToColor(style.OffFill));
            var hasBorder = style.BorderThickness > 0.001;
            // With no border of its own a lit light keeps the rim, so a dim one never reads as off.
            Color? edge = _look.IsOn && (style.BorderUsesLightColour || !hasBorder) ? colour
                : hasBorder && style.BorderColour is { } border ? ThemeResourceApplier.ToColor(border) : null;
            _shape.StrokeThickness = edge is null ? 0 : hasBorder ? style.BorderThickness : _rim.StrokeThickness;
            _shape.Stroke = edge is { } line ? new SolidColorBrush(line) : null;
        }
        if (_artwork is not null && _isArtworkOn != _look.IsOn) RedrawArtwork(style);
        var ink = _look.IsOn ? _bulb.Foreground : new SolidColorBrush(ThemeResourceApplier.ToColor(style.OffGlyph));
        if (_mark is FontIcon icon) icon.Foreground = ink;
        else if (_mark is Shape path) path.Fill = ink;
        if (_glow is null) return;
        _glow.Visibility = Ui.Show(_look.IsOn);
        if (!_look.IsOn) return;
        var glow = new RadialGradientBrush();
        glow.GradientStops.Add(new GradientStop { Color = Color.FromArgb((byte)Math.Clamp(Math.Round(style.GlowStrength * 140), 0, 140), colour.R, colour.G, colour.B), Offset = 0.2 });
        glow.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, colour.R, colour.G, colour.B), Offset = 1 });
        _glow.Fill = glow;
    }

    /// <summary>Artwork has its own colours when the light is on and one plain colour when it is off.</summary>
    private void RedrawArtwork(LightIndicatorStyle style)
    {
        Children.Remove(_artwork);
        _isArtworkOn = _look.IsOn;
        _artwork = LightIndicatorStyler.BuildArtwork(style, ActualWidth, _isArtworkOn);
        if (_artwork is not null) Children.Add(_artwork);
    }
}
