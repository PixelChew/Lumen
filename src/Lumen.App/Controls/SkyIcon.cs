using Lumen.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Lumen.App.Controls;

/// <summary>A weather icon. Windows has no icon for rain or part cloud, so those add a few lines to its cloud.</summary>
public sealed partial class SkyIcon : Grid
{
    public static readonly DependencyProperty SkyProperty = DependencyProperty.Register(nameof(Sky), typeof(Sky), typeof(SkyIcon), new PropertyMetadata(Sky.Clear, Changed));
    public static readonly DependencyProperty IsNightProperty = DependencyProperty.Register(nameof(IsNight), typeof(bool), typeof(SkyIcon), new PropertyMetadata(false, Changed));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(SkyIcon), new PropertyMetadata(22.0, Changed));

    public SkyIcon()
    {
        Draw();
        Loaded += (_, _) => Draw();
        ActualThemeChanged += (_, _) => Draw();
    }

    public Sky Sky { get => (Sky)GetValue(SkyProperty); set => SetValue(SkyProperty, value); }
    public bool IsNight { get => (bool)GetValue(IsNightProperty); set => SetValue(IsNightProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    private Brush? _ink, _sunInk;

    /// <summary>A theme's colours for the icon and for its sun by day. Null keeps the usual black or white.</summary>
    public void SetInk(Brush? ink, Brush? sun)
    {
        if (ReferenceEquals(_ink, ink) && ReferenceEquals(_sunInk, sun)) return;
        (_ink, _sunInk) = (ink, sun);
        Draw();
    }

    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs e) => ((SkyIcon)sender).Draw();

    private void Draw()
    {
        Children.Clear();
        (Width, Height) = (Size, Size);
        var ink = _ink ?? new SolidColorBrush(ActualTheme == ElementTheme.Light ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);
        var sunInk = IsNight ? ink : _sunInk ?? ink;
        var sun = Ui.SkyGlyph(Sky.Clear, IsNight);
        var cloud = Ui.SkyGlyph(Sky.Cloudy, IsNight);
        switch (Sky)
        {
            case Sky.Clear:
                Add(sun, Size, 0, 0, sunInk);
                return;
            case Sky.PartlyCloudy:
                Add(sun, Size * 0.5, 0, 0, sunInk);
                Add(cloud, Size * 0.82, 0.18, 0.2);
                return;
        }
        Add(cloud, Size * 0.95, 0.02, Sky == Sky.Cloudy ? 0.02 : -0.12);
        switch (Sky)
        {
            case Sky.Rain:
                foreach (var x in new[] { 0.32, 0.52, 0.72 }) Line(0.06, new(x, 0.78), new(x - 0.06, 0.94));
                break;
            case Sky.Storm:
                Line(0.06, new(0.56, 0.62), new(0.42, 0.8), new(0.58, 0.8), new(0.46, 0.98));
                break;
            case Sky.Fog:
                Line(0.06, new(0.18, 0.82), new(0.82, 0.82));
                Line(0.06, new(0.28, 0.95), new(0.72, 0.95));
                break;
            case Sky.Snow:
                foreach (var x in new[] { 0.3, 0.5, 0.7 }) Line(0.1, new(x, 0.88), new(x + 0.01, 0.88));
                break;
        }

        void Add(string glyph, double size, double x, double y, Brush? fill = null) => Children.Add(new FontIcon
        {
            Glyph = glyph, FontSize = size, Foreground = fill ?? ink, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(x * Size, y * Size, -Size, -Size),
        });

        void Line(double thickness, params ReadOnlySpan<Point> path)
        {
            var points = new PointCollection();
            foreach (var point in path) points.Add(new Point(point.X * Size, point.Y * Size));
            Children.Add(new Polyline
            {
                Points = points, Stroke = ink, StrokeThickness = Size * thickness,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            });
        }
    }
}
