using System.Numerics;
using Lumen.Presentation.Lights;
using Lumen.Presentation.Look;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Color = Windows.UI.Color;

namespace Lumen.App.Controls;

/// <summary>
/// Soft colour from the album cover behind the Music screen. It drifts only while music plays.
/// The drift is only a few pixels a step, so ten steps a second look smooth and cost far less than
/// redrawing with every screen refresh.
/// </summary>
public sealed partial class MusicGlow : Grid
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    private sealed record Light(Ellipse Shape, TranslateTransform Place, double Brightness, double MoveX, double MoveY, double Seconds);

    private readonly Light[] _lights;
    private readonly DispatcherQueueTimer _timer;
    private CoverColours? _colours;
    private double _time;

    public MusicGlow()
    {
        IsHitTestVisible = false;
        ElementCompositionPreview.GetElementVisual(this).Opacity = 0;
        // A new song's colour melts into the last one.
        BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(600) };
        _lights = [Add(1300, -300, -350, 420, 160, 34, 0.95), Add(1200, 700, 200, -380, -220, 46, 0.75), Add(900, 300, 500, 300, -260, 58, 0.6)];
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = Step;
        _timer.Tick += (_, _) => Move();
        // A tick after the window has gone would crash Lumen as it closes.
        Unloaded += (_, _) => _timer.Stop();
    }

    public void Show(bool isShown, bool isPlaying, CoverColours colours)
    {
        Fade(isShown);
        if (isShown && _colours != colours)
        {
            _colours = colours;
            Background = Ui.Brush(MainColour.Shade(colours.Main, 0.3));
            for (var i = 0; i < _lights.Length; i++)
                _lights[i].Shape.Fill = Glow(MainColour.Shade(i == 1 ? colours.Second : colours.Main, _lights[i].Brightness));
        }
        var shouldMove = isShown && isPlaying;
        if (shouldMove == _timer.IsRunning) return;
        if (shouldMove) _timer.Start();
        else _timer.Stop();
    }

    private bool _isShown;
    private bool _hasShown;

    /// <summary>Fades in or out from wherever it is. Started here so that it always runs.</summary>
    private void Fade(bool isShown)
    {
        if (isShown == _isShown) return;
        _isShown = isShown;
        var visual = ElementCompositionPreview.GetElementVisual(this);
        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        // With no first key frame it starts from what shows now.
        if (!_hasShown) fade.InsertKeyFrame(0, 0);
        _hasShown = true;
        fade.InsertKeyFrame(1, isShown ? 1 : 0,
            visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0), new Vector2(0.2f, 1)));
        fade.Duration = TimeSpan.FromMilliseconds(700);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Called as the window closes.</summary>
    public void Stop() => _timer.Stop();

    private void Move()
    {
        _time += Step.TotalSeconds;
        foreach (var light in _lights)
        {
            // There and back, slowing at each end.
            var part = (1 - Math.Cos(2 * Math.PI * _time / light.Seconds)) / 2;
            (light.Place.X, light.Place.Y) = (light.MoveX * part, light.MoveY * part);
        }
    }

    private static RadialGradientBrush Glow(Rgb c)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0xC0, c.R, c.G, c.B), Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = Color.FromArgb(0, c.R, c.G, c.B), Offset = 1 });
        return brush;
    }

    private Light Add(double size, double x, double y, double moveX, double moveY, double seconds, double brightness)
    {
        var place = new TranslateTransform();
        var shape = new Ellipse
        {
            Width = size, Height = size, Margin = new Thickness(x, y, -3000, -3000), RenderTransform = place,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        Children.Add(shape);
        return new Light(shape, place, brightness, moveX, moveY, seconds);
    }
}
