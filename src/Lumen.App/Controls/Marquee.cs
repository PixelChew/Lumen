using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Lumen.App.Controls;

/// <summary>
/// One line of text that scrolls to its end and back when it is too long for its place. It rests at both ends.
/// Text that fits stays still. The graphics chip does the scrolling.
/// </summary>
public sealed partial class Marquee : Panel
{
    private const double PixelsASecond = 40;
    private const double Rest = 2.5;

    private TextBlock? _text;
    /// <summary>How far the text is scrolling now. Zero while it is still.</summary>
    private double _distance;

    public Marquee()
    {
        Loaded += (_, _) => InvalidateArrange();
        Unloaded += (_, _) => Scroll(0);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Text() is not { } text) return new Size();
        text.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        return new Size(Math.Min(text.DesiredSize.Width, availableSize.Width), text.DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Text() is not { } text) return finalSize;
        var width = text.DesiredSize.Width;
        var spare = finalSize.Width - width;
        var left = spare > 0 && text.TextAlignment == TextAlignment.Center ? spare / 2 : 0;
        text.Arrange(new Rect(left, 0, width, finalSize.Height));
        Clip = new RectangleGeometry { Rect = new Rect(0, 0, finalSize.Width, finalSize.Height) };
        // A pixel of rounding is not worth scrolling for.
        Scroll(spare < -1 ? -spare : 0);
        return finalSize;
    }

    private TextBlock? Text()
    {
        if (_text is not null || Children.Count == 0 || Children[0] is not TextBlock text) return _text;
        _text = text;
        ElementCompositionPreview.SetIsTranslationEnabled(text, true);
        // New words start from their beginning.
        text.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) =>
        {
            Scroll(0);
            InvalidateMeasure();
            InvalidateArrange();
        });
        return _text;
    }

    private void Scroll(double distance)
    {
        if (_text is null || Math.Abs(distance - _distance) < 0.5) return;
        _distance = distance;
        var visual = ElementCompositionPreview.GetElementVisual(_text);
        visual.StopAnimation("Translation");
        visual.Properties.InsertVector3("Translation", Vector3.Zero);
        if (distance == 0) return;

        var travel = distance / PixelsASecond;
        var whole = 2 * (Rest + travel);
        var steady = visual.Compositor.CreateLinearEasingFunction();
        var end = new Vector3((float)-distance, 0, 0);
        var move = visual.Compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0, Vector3.Zero);
        move.InsertKeyFrame((float)(Rest / whole), Vector3.Zero);
        move.InsertKeyFrame((float)((Rest + travel) / whole), end, steady);
        move.InsertKeyFrame((float)((2 * Rest + travel) / whole), end);
        move.InsertKeyFrame(1, Vector3.Zero, steady);
        move.Duration = TimeSpan.FromSeconds(whole);
        move.IterationBehavior = Microsoft.UI.Composition.AnimationIterationBehavior.Forever;
        visual.StartAnimation("Translation", move);
    }
}
