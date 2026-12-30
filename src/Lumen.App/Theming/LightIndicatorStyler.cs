using System.Globalization;
using Lumen.App.Controls;
using Lumen.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Point = Windows.Foundation.Point;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: styles WinUI 3 light indicator shapes, borders and halos around bulbs without ever changing a lit bulb's real colour.
/// </summary>
internal static class LightIndicatorStyler
{
    /// <summary>Builds a shape element for the requested indicator style. Reusable by LightIcon.</summary>
    public static UIElement BuildShape(LightIndicatorStyle style, double size)
    {
        var safeSize = Math.Max(4, size);
        return style.Shape switch
        {
            LightIndicatorShape.Square => new Rectangle
            {
                Width = safeSize,
                Height = safeSize,
                RadiusX = style.CornerRadius ?? 0,
                RadiusY = style.CornerRadius ?? 0,
            },
            LightIndicatorShape.RoundedSquare => new Rectangle
            {
                Width = safeSize,
                Height = safeSize,
                RadiusX = style.CornerRadius ?? safeSize * 0.24,
                RadiusY = style.CornerRadius ?? safeSize * 0.24,
            },
            LightIndicatorShape.Squircle => new Rectangle
            {
                Width = safeSize,
                Height = safeSize,
                RadiusX = style.CornerRadius ?? safeSize * 0.34,
                RadiusY = style.CornerRadius ?? safeSize * 0.34,
            },
            LightIndicatorShape.Pill => new Rectangle
            {
                Width = safeSize,
                Height = safeSize * 0.62,
                RadiusX = style.CornerRadius ?? safeSize * 0.31,
                RadiusY = style.CornerRadius ?? safeSize * 0.31,
                VerticalAlignment = VerticalAlignment.Center,
            },
            LightIndicatorShape.Diamond => new Rectangle
            {
                Width = safeSize * 0.76,
                Height = safeSize * 0.76,
                RadiusX = style.CornerRadius ?? safeSize * 0.08,
                RadiusY = style.CornerRadius ?? safeSize * 0.08,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform { Angle = 45 },
            },
            LightIndicatorShape.Custom when TryParseGeometry(style.CustomPath, out var geometry) && geometry is not null => new ShapePath
            {
                Data = geometry,
                Width = safeSize,
                Height = safeSize,
                Stretch = Stretch.Uniform,
            },
            _ => new Ellipse
            {
                Width = safeSize,
                Height = safeSize,
            },
        };
    }

    /// <summary>Builds a glyph element (SVG path or FontIcon) for the indicator style. Reusable by LightIcon.</summary>
    public static FrameworkElement? ApplyGlyph(LightIndicatorStyle style, double size)
    {
        if (size <= 0)
            return null;

        var scale = Math.Clamp(style.GlyphScale, 0.5, 1.6);
        if (!string.IsNullOrWhiteSpace(style.GlyphPath) && TryParseGeometry(style.GlyphPath, out var geometry) && geometry is not null)
        {
            var glyphSize = size * 0.46 * scale;
            return new ShapePath
            {
                Data = geometry,
                Width = glyphSize,
                Height = glyphSize,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        return new FontIcon
        {
            Glyph = string.IsNullOrWhiteSpace(style.Glyph) ? "\uEA80" : style.Glyph,
            FontSize = size * 0.42 * scale,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    /// <summary>
    /// The theme's artwork, which goes over the shape in place of the glyph. Null when it has none.
    /// A light that is off draws it all in the off glyph colour.
    /// </summary>
    public static FrameworkElement? BuildArtwork(LightIndicatorStyle style, double size, bool isOn) =>
        ThemeArtwork.Build(style.Artwork, size, isOn ? null : ThemeResourceApplier.ToColor(style.OffGlyph));

    public static void ApplyToTree(DependencyObject root, LightIndicatorStyle style)
    {
        if (IsDefaultStyle(style))
        {
            RestoreTree(root);
            return;
        }

        Walk(root, icon => icon.Indicator = style);
    }

    public static void RestoreTree(DependencyObject root) => Walk(root, static icon => icon.Indicator = null);

    private static bool IsDefaultStyle(LightIndicatorStyle style) =>
        style.Shape == LightIndicatorShape.Circle
        && style.CornerRadius is null
        && string.IsNullOrEmpty(style.CustomPath)
        && style.Glyph == "\uEA80"
        && string.IsNullOrEmpty(style.GlyphPath)
        && Math.Abs(style.GlyphScale - 1.0) < 0.001
        && style.OffFill == BuiltInThemes.Default.LightIndicator.OffFill
        && style.OffGlyph == BuiltInThemes.Default.LightIndicator.OffGlyph
        && style.GlowStrength <= 0.001
        && style.BorderThickness <= 0.001
        && style.BorderColour is null
        && !style.BorderUsesLightColour
        && style.Artwork is not { Count: > 0 };

    /// <summary>Every light icon on a tile, alone or in a group.</summary>
    private static void Walk(DependencyObject from, Action<LightIcon> apply, bool isInTile = false)
    {
        var count = VisualTreeHelper.GetChildrenCount(from);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is LightIcon icon)
            {
                if (isInTile) apply(icon);
                continue;
            }
            Walk(child, apply, isInTile || child is TileView);
        }
    }

    /// <summary>
    /// Minimal Native AOT-safe SVG path-data parser supporting M/m, L/l, H/h, V/v, C/c, Q/q and Z/z.
    /// Avoids reflection or XamlBindingHelper string conversion.
    /// </summary>
    internal static bool TryParseGeometry(string? data, out Geometry? geometry)
    {
        geometry = null;
        if (string.IsNullOrWhiteSpace(data))
            return false;

        try
        {
            var result = new PathGeometry();
            PathFigure? figure = null;
            var current = new Point(0, 0);
            var start = new Point(0, 0);
            var i = 0;
            var cmd = '\0';

            while (i < data.Length)
            {
                SkipSeparators(data, ref i);
                if (i >= data.Length) break;

                if (char.IsLetter(data[i]))
                {
                    cmd = data[i++];
                }
                else if (cmd == '\0')
                {
                    return false;
                }

                switch (cmd)
                {
                    case 'M':
                    case 'm':
                    {
                        if (!TryReadNumber(data, ref i, out var x) || !TryReadNumber(data, ref i, out var y))
                            return false;
                        var pt = cmd == 'm' ? new Point(current.X + x, current.Y + y) : new Point(x, y);
                        figure = new PathFigure { StartPoint = pt, IsFilled = true };
                        result.Figures.Add(figure);
                        current = start = pt;
                        cmd = cmd == 'm' ? 'l' : 'L';
                        break;
                    }
                    case 'L':
                    case 'l':
                    {
                        if (figure is null || !TryReadNumber(data, ref i, out var x) || !TryReadNumber(data, ref i, out var y))
                            return false;
                        var pt = cmd == 'l' ? new Point(current.X + x, current.Y + y) : new Point(x, y);
                        figure.Segments.Add(new LineSegment { Point = pt });
                        current = pt;
                        break;
                    }
                    case 'H':
                    case 'h':
                    {
                        if (figure is null || !TryReadNumber(data, ref i, out var x))
                            return false;
                        var pt = new Point(cmd == 'h' ? current.X + x : x, current.Y);
                        figure.Segments.Add(new LineSegment { Point = pt });
                        current = pt;
                        break;
                    }
                    case 'V':
                    case 'v':
                    {
                        if (figure is null || !TryReadNumber(data, ref i, out var y))
                            return false;
                        var pt = new Point(current.X, cmd == 'v' ? current.Y + y : y);
                        figure.Segments.Add(new LineSegment { Point = pt });
                        current = pt;
                        break;
                    }
                    case 'C':
                    case 'c':
                    {
                        if (figure is null
                            || !TryReadNumber(data, ref i, out var x1) || !TryReadNumber(data, ref i, out var y1)
                            || !TryReadNumber(data, ref i, out var x2) || !TryReadNumber(data, ref i, out var y2)
                            || !TryReadNumber(data, ref i, out var x) || !TryReadNumber(data, ref i, out var y))
                            return false;
                        var rel = cmd == 'c';
                        var p1 = rel ? new Point(current.X + x1, current.Y + y1) : new Point(x1, y1);
                        var p2 = rel ? new Point(current.X + x2, current.Y + y2) : new Point(x2, y2);
                        var pt = rel ? new Point(current.X + x, current.Y + y) : new Point(x, y);
                        figure.Segments.Add(new BezierSegment { Point1 = p1, Point2 = p2, Point3 = pt });
                        current = pt;
                        break;
                    }
                    case 'Q':
                    case 'q':
                    {
                        if (figure is null
                            || !TryReadNumber(data, ref i, out var x1) || !TryReadNumber(data, ref i, out var y1)
                            || !TryReadNumber(data, ref i, out var x) || !TryReadNumber(data, ref i, out var y))
                            return false;
                        var rel = cmd == 'q';
                        var p1 = rel ? new Point(current.X + x1, current.Y + y1) : new Point(x1, y1);
                        var pt = rel ? new Point(current.X + x, current.Y + y) : new Point(x, y);
                        figure.Segments.Add(new QuadraticBezierSegment { Point1 = p1, Point2 = pt });
                        current = pt;
                        break;
                    }
                    case 'Z':
                    case 'z':
                        if (figure is not null)
                        {
                            figure.IsClosed = true;
                            current = start;
                        }
                        cmd = '\0';
                        break;
                    default:
                        return false;
                }
            }

            if (result.Figures.Count == 0)
                return false;

            geometry = result;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static void SkipSeparators(string s, ref int i)
    {
        while (i < s.Length && (char.IsWhiteSpace(s[i]) || s[i] == ','))
            i++;
    }

    private static bool TryReadNumber(string s, ref int i, out double value)
    {
        value = 0;
        SkipSeparators(s, ref i);
        var start = i;
        if (i < s.Length && s[i] is '+' or '-') i++;
        var hasDigit = false;
        while (i < s.Length && char.IsDigit(s[i])) { hasDigit = true; i++; }
        if (i < s.Length && s[i] == '.')
        {
            i++;
            while (i < s.Length && char.IsDigit(s[i])) { hasDigit = true; i++; }
        }
        if (hasDigit && i < s.Length && s[i] is 'e' or 'E')
        {
            i++;
            if (i < s.Length && s[i] is '+' or '-') i++;
            while (i < s.Length && char.IsDigit(s[i])) i++;
        }

        if (!hasDigit)
            return false;

        return double.TryParse(s.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }
}
