using Lumen.Core;
using Lumen.Presentation.Look;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Color = Windows.UI.Color;

using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Lumen.App.Controls;

/// <summary>The sky and hills behind the weather, as in the approved pictures. Nothing in it moves.</summary>
public sealed partial class WeatherScene : Grid
{
    private readonly record struct Look(Sky Sky, bool IsNight, bool IsSunset);

    private readonly Canvas _air = new();
    private readonly Path _far = new() { VerticalAlignment = VerticalAlignment.Bottom, Stretch = Stretch.Fill };
    private readonly Path _near = new() { VerticalAlignment = VerticalAlignment.Bottom, Stretch = Stretch.Fill };
    private Look? _look;

    public WeatherScene()
    {
        _far.Data = Hill(0.22, -0.1, 0.32, 0.63, -0.06, 0.16);
        _near.Data = Hill(0.41, -0.18, 0.47, 0.82, -0.12, 0.29);
        Children.Add(_air);
        Children.Add(_far);
        Children.Add(_near);
        SizeChanged += (_, _) => Draw();
    }

    /// <summary>Overcast, fog and snow are pale by day, so their words are dark.</summary>
    public static bool IsPale(Sky sky, bool isNight) => !isNight && sky is Sky.Cloudy or Sky.Fog or Sky.Snow;

    public void Show(Sky sky, bool isNight, bool isSunset)
    {
        var look = new Look(sky, isNight, isSunset);
        if (_look == look) return;
        _look = look;
        Draw();
    }

    private void Draw()
    {
        var (width, height) = (ActualWidth, ActualHeight);
        if (width <= 0 || height <= 0 || _look is not { } look) return;
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, width, height) };
        _far.Height = height * 0.37;
        _near.Height = height * 0.2;
        var (sky, isNight, isSunset) = look;
        var isOpen = sky is Sky.Clear or Sky.PartlyCloudy;
        var (top, bottom, far, near) = isSunset ? (0x3A2C55, 0xC4694F, 0x3B2A40, 0x281D30) : (sky, isNight) switch
        {
            (Sky.Clear or Sky.PartlyCloudy, true) => (0x1A2444, 0x2C3F6B, 0x22345A, 0x1B2A48),
            (Sky.Rain, _) => (0x2B3238, 0x545D66, 0x37453F, 0x28332F),
            (Sky.Storm, _) => (0x0E1122, 0x2B3050, 0x1D2233, 0x151927),
            (_, true) => (0x151C2C, 0x2B374D, 0x1F2A3C, 0x182130),
            (Sky.Clear, false) => (0x164784, 0x5897D1, 0x318351, 0x1A5531),
            (Sky.PartlyCloudy, false) => (0x1D4B80, 0x5F92C2, 0x317A50, 0x1F5B38),
            (Sky.Fog, false) => (0xC9D3DC, 0xE4EAEE, 0xBCC9CF, 0xA9B8BF),
            (Sky.Snow, false) => (0xBFCBD8, 0xE3E9EF, 0xF2F5F8, 0xDDE4EA),
            _ => (0xA9B6C2, 0xD5DBE1, 0x93A897, 0x758D7B),
        };
        var air = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        air.GradientStops.Add(new GradientStop { Color = Solid(top), Offset = 0 });
        air.GradientStops.Add(new GradientStop { Color = Solid(bottom), Offset = 1 });
        Background = air;
        _far.Fill = new SolidColorBrush(Solid(far));
        _near.Fill = new SolidColorBrush(Solid(near));

        _air.Children.Clear();
        if (isSunset) Sun(0.62, 0xFFB26B);
        else if (isOpen && !isNight) Sun(sky == Sky.Clear ? 0.4 : 0.2, 0xFFE9A8);
        else if (isOpen) Stars();
        AddClouds(sky, isNight, isSunset, width, height);
        if (sky is Sky.Rain or Sky.Storm) Rain();
        if (sky == Sky.Storm) Lightning();
        if (sky == Sky.Snow) Snow();

        void Glow(double x, double y, double across, double tall, Color colour, double strength)
        {
            var brush = new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop { Color = colour, Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, colour.R, colour.G, colour.B), Offset = 1 });
            Place(new Ellipse { Width = across, Height = tall, Fill = brush, Opacity = strength }, x - across / 2, y - tall / 2);
        }

        void Sun(double y, int colour)
        {
            Glow(width * 0.47, height * y, height * 0.95, height * 0.95, Solid(colour), 0.45);
            Dot(width * 0.47, height * y, height * 0.2, Solid(colour));
        }

        void Dot(double x, double y, double size, Color colour) =>
            Place(new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(colour) }, x - size / 2, y - size / 2);

        void Stars()
        {
            Point[] stars = [new(0.05, 0.12), new(0.14, 0.23), new(0.26, 0.1), new(0.35, 0.26), new(0.44, 0.13), new(0.53, 0.08), new(0.6, 0.3), new(0.75, 0.07), new(0.9, 0.11)];
            for (var i = 0; i < stars.Length; i++) Dot(width * stars[i].X, height * stars[i].Y, 2, Color.FromArgb(i % 2 == 0 ? (byte)0xA0 : (byte)0x50, 255, 255, 255));
        }

        void Rain()
        {
            for (var i = 0; i < 26; i++)
            {
                var (x, y) = (width * (i * 0.383 % 1), height * (i * 0.271 % 0.7));
                _air.Children.Add(new Line
                {
                    X1 = x, Y1 = y, X2 = x - height * 0.025, Y2 = y + height * 0.1, StrokeThickness = 1,
                    Stroke = new SolidColorBrush(Color.FromArgb(0x4A, 255, 255, 255)),
                });
            }
        }

        void Lightning()
        {
            Glow(width * 0.47, height * 0.12, width * 0.2, height * 0.5, Solid(0xC9D2FF), 0.8);
            Point[] bolt = [new(0.472, 0.15), new(0.466, 0.36), new(0.474, 0.42), new(0.464, 0.6), new(0.469, 0.66), new(0.461, 0.82)];
            var points = new PointCollection();
            foreach (var point in bolt) points.Add(new Point(width * point.X, height * point.Y));
            _air.Children.Add(new Polyline { Points = points, StrokeThickness = 2, Stroke = new SolidColorBrush(Solid(0xF4F6FF)) });
        }

        void Snow()
        {
            for (var i = 0; i < 30; i++) Dot(width * (i * 0.383 % 1), height * (i * 0.271 % 0.75), 4, Color.FromArgb(0xE0, 255, 255, 255));
        }

        void Place(UIElement shape, double x, double y)
        {
            Canvas.SetLeft(shape, x);
            Canvas.SetTop(shape, y);
            _air.Children.Add(shape);
        }
    }

    private void AddClouds(Sky sky, bool isNight, bool isSunset, double width, double height)
    {
        // Each cloud is light on top and shaded underneath. These are the further and then the nearer colours.
        var (backTop, backBottom, frontTop, frontBottom) = (sky, isNight, isSunset) switch
        {
            (Sky.Rain, _, _) => (0x4C5660, 0x3E4750, 0x5E6872, 0x434C55),
            (Sky.Storm, _, _) => (0x272C4B, 0x1C203A, 0x373D61, 0x212742),
            (_, _, true) => (0xB8827E, 0x86566A, 0xC6A295, 0xAB7274),
            (_, true, _) => (0x324061, 0x263251, 0x425175, 0x2C3A59),
            (Sky.PartlyCloudy, _, _) => (0x99B4D2, 0x769AC2, 0xB6C6D8, 0x8FADCE),
            _ => (0xC3CDD6, 0xAAB5C2, 0xE5E9EC, 0xC6CFD8),
        };
        var back = Shade(backTop, backBottom);
        var front = Shade(frontTop, frontBottom);
        foreach (var cloud in Clouds.Place(sky, width, height))
        {
            var shape = new Path { Data = Puff(cloud.IsFlipped), Stretch = Stretch.Fill, Width = cloud.Width, Height = cloud.Height, Fill = cloud.IsFront ? front : back };
            Canvas.SetLeft(shape, cloud.Left);
            Canvas.SetTop(shape, cloud.Top);
            _air.Children.Add(shape);
        }
    }

    private static LinearGradientBrush Shade(int top, int bottom)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        brush.GradientStops.Add(new GradientStop { Color = Solid(top), Offset = 0.15 });
        brush.GradientStops.Add(new GradientStop { Color = Solid(bottom), Offset = 1 });
        return brush;
    }

    /// <summary>One cloud with a flat base and three rounded tops, in a box one wide and one tall.</summary>
    private static PathGeometry Puff(bool isFlipped)
    {
        Point At(double x, double y) => new(isFlipped ? 1 - x : x, y);
        var figure = new PathFigure { StartPoint = At(0.16, 1), IsClosed = true };
        void Curve(double x1, double y1, double x2, double y2, double x, double y) =>
            figure.Segments.Add(new BezierSegment { Point1 = At(x1, y1), Point2 = At(x2, y2), Point3 = At(x, y) });
        Curve(0.07, 1, 0, 0.87, 0, 0.75);
        Curve(0, 0.60, 0.09, 0.49, 0.21, 0.50);
        Curve(0.20, 0.30, 0.32, 0.20, 0.41, 0.28);
        Curve(0.45, 0.10, 0.54, 0, 0.64, 0);
        Curve(0.77, 0, 0.85, 0.20, 0.83, 0.43);
        Curve(0.93, 0.43, 1, 0.56, 1, 0.71);
        Curve(1, 0.87, 0.93, 1, 0.84, 1);
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static Color Solid(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    /// <summary>One wave, in a box one wide and one tall.</summary>
    private static PathGeometry Hill(double start, double rise, double middle, double dip, double lift, double end)
    {
        var figure = new PathFigure { StartPoint = new Point(0, start), IsClosed = true };
        figure.Segments.Add(new BezierSegment { Point1 = new Point(0.18, rise), Point2 = new Point(0.31, 0.04), Point3 = new Point(0.5, middle) });
        figure.Segments.Add(new BezierSegment { Point1 = new Point(0.68, dip), Point2 = new Point(0.84, lift), Point3 = new Point(1, end) });
        figure.Segments.Add(new LineSegment { Point = new Point(1, 1) });
        figure.Segments.Add(new LineSegment { Point = new Point(0, 1) });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }
}
