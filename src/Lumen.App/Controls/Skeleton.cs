using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Controls;

/// <summary>
/// A soft pulsing shape that holds the place of something still loading. The graphics chip does the pulsing,
/// and nothing runs once it is not needed.
/// </summary>
public sealed partial class Skeleton : UserControl
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(Skeleton),
        new PropertyMetadata(false, static (sender, _) => ((Skeleton)sender).Update()));
    public static readonly DependencyProperty RoundProperty = DependencyProperty.Register(nameof(Round), typeof(CornerRadius), typeof(Skeleton),
        new PropertyMetadata(new CornerRadius(4), static (sender, _) => ((Skeleton)sender)._shape.CornerRadius = ((Skeleton)sender).Round));

    private readonly Border _shape = new() { Background = ResolveBrush(), CornerRadius = new CornerRadius(4) };
    private bool _isPulsing;

    private static Brush ResolveBrush() =>
        Application.Current.Resources.TryGetValue("SkeletonBrush", out var value) && value is Brush brush
            ? brush
            : new SolidColorBrush(Windows.UI.Color.FromArgb(0x33, 255, 255, 255));

    public Skeleton()
    {
        Content = _shape;
        (IsHitTestVisible, IsTabStop, Visibility) = (false, false, Visibility.Collapsed);
        (HorizontalContentAlignment, VerticalContentAlignment) = (HorizontalAlignment.Stretch, VerticalAlignment.Stretch);
        Loaded += (_, _) => Update();
        Unloaded += (_, _) => Pulse(false);
    }

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public CornerRadius Round { get => (CornerRadius)GetValue(RoundProperty); set => SetValue(RoundProperty, value); }

    private void Update()
    {
        Visibility = Ui.Show(IsActive);
        Pulse(IsActive && IsLoaded);
    }

    private void Pulse(bool on)
    {
        if (on == _isPulsing) return;
        _isPulsing = on;
        var visual = ElementCompositionPreview.GetElementVisual(_shape);
        if (!on)
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = 1;
            return;
        }
        var ease = visual.Compositor.CreateCubicBezierEasingFunction(new Vector2(0.4f, 0), new Vector2(0.6f, 1));
        var pulse = visual.Compositor.CreateScalarKeyFrameAnimation();
        pulse.InsertKeyFrame(0, 1);
        pulse.InsertKeyFrame(0.5f, 0.35f, ease);
        pulse.InsertKeyFrame(1, 1, ease);
        pulse.Duration = TimeSpan.FromSeconds(1.6);
        pulse.IterationBehavior = Microsoft.UI.Composition.AnimationIterationBehavior.Forever;
        visual.StartAnimation("Opacity", pulse);
    }
}
