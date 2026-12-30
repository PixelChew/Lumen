using Lumen.Core.Theming;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Color = Windows.UI.Color;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: draws a theme's own artwork layers with WinUI 3 paths. The drawing always comes from the theme file.
/// </summary>
internal static class ThemeArtwork
{
    private const double Space = 100;

    /// <summary>
    /// The layers scaled from 100 x 100 to <paramref name="size"/>, or null when there is nothing to draw.
    /// <paramref name="onlyInk"/> takes the place of every colour, and each layer keeps its own see-through amount.
    /// </summary>
    public static FrameworkElement? Build(IReadOnlyList<ArtworkLayer>? layers, double size, Color? onlyInk = null)
    {
        if (layers is not { Count: > 0 } || !double.IsFinite(size) || size <= 0) return null;

        var scale = size / Space;
        var canvas = new Canvas
        {
            Width = size,
            Height = size,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var layer in layers)
        {
            var hasStroke = layer.Stroke is not null && layer.StrokeThickness > 0;
            if (layer.Fill is null && !hasStroke) continue;
            if (!LightIndicatorStyler.TryParseGeometry(layer.Path, out var geometry) || geometry is null) continue;

            // Scaling the geometry rather than the element keeps the edges sharp.
            geometry.Transform = new ScaleTransform { ScaleX = scale, ScaleY = scale };
            var path = new ShapePath { Data = geometry, Opacity = layer.Opacity };
            // A layer with only a stroke gets no fill, so an open line is never closed up and filled in.
            if (layer.Fill is { } fill) path.Fill = Ink(fill, onlyInk);
            if (hasStroke && layer.Stroke is { } stroke)
            {
                path.Stroke = Ink(stroke, onlyInk);
                path.StrokeThickness = layer.StrokeThickness * scale;
            }
            canvas.Children.Add(path);
        }
        return canvas.Children.Count > 0 ? canvas : null;
    }

    private static SolidColorBrush Ink(ThemeRgba own, Color? onlyInk) => new(onlyInk is { } ink
        ? Color.FromArgb((byte)(ink.A * own.A / 255), ink.R, ink.G, ink.B)
        : ThemeResourceApplier.ToColor(own));
}
