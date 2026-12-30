using System.Numerics;
using Lumen.Presentation.Look;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Lumen.App.Controls;

/// <summary>
/// The album cover filling the screen, with the song, artist and album under it. The cover grows out of its place
/// on the Music screen and shrinks back into it. The graphics chip runs the animations.
/// </summary>
public sealed partial class AlbumArtView : Grid
{
    private const double Above = 40;
    private const double Below = 190;
    private static readonly TimeSpan ZoomIn = TimeSpan.FromMilliseconds(420);
    private static readonly TimeSpan ZoomOut = TimeSpan.FromMilliseconds(320);

    private readonly Border _back = new();
    private readonly CoverArt _art = new() { DecodeWidth = 1280 };
    /// <summary>The picture already loaded on the Music screen, shown until the sharper one is ready.</summary>
    private readonly Image _under = new() { Stretch = Stretch.UniformToFill };
    private bool _isNew;
    private readonly Border _frame;
    private readonly TextBlock _title = Line(36, 1);
    private readonly TextBlock _byline = Line(20, 0.85);
    private readonly StackPanel _words;
    private readonly Button _close;
    private CoverColours? _colours;
    private Rect _from;
    private int _turn;

    public AlbumArtView()
    {
        Visibility = Visibility.Collapsed;
        _frame = new Border
        {
            Child = new Grid { Children = { _under, _art } }, CornerRadius = new CornerRadius(16), Margin = new Thickness(0, Above, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
        };
        ElementCompositionPreview.SetIsTranslationEnabled(_frame, true);

        _title.FontFamily = new FontFamily("Segoe UI Variable Display");
        _title.FontWeight = FontWeights.SemiBold;
        _words = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Top, Children = { new Marquee { Children = { _title } }, new Marquee { Children = { _byline } } } };

        _close = new Button
        {
            Width = 44, Height = 44, Padding = new Thickness(0), Margin = new Thickness(0, 32, 32, 0),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Style = (Style)Application.Current.Resources["SubtleButtonStyle"],
            Content = new FontIcon { FontSize = 16, Glyph = "\uE8BB" },
        };
        AutomationProperties.SetName(_close, "Close album art");
        _close.Click += (_, _) => Close();

        Children.Add(_back);
        Children.Add(_frame);
        Children.Add(_words);
        Children.Add(_close);
        SizeChanged += (_, e) => Place(e.NewSize.Width, e.NewSize.Height);
    }

    /// <summary>False as soon as it starts to close.</summary>
    public bool IsOpen { get; private set; }

    public event EventHandler? Closed;

    /// <summary>Zooms in from the cover at this place. The screen is the size of everything in the window.</summary>
    public void Open(Rect from, Size screen, ImageSource? loaded)
    {
        if (IsOpen) return;
        IsOpen = true;
        _turn++;
        _from = from;
        _under.Source = loaded;
        _art.ShowsLoading = loaded is null;
        _isNew = true;
        Visibility = Visibility.Visible;
        IsHitTestVisible = true;
        Place(screen.Width, screen.Height);
        Animate(true, screen.Width);
    }

    /// <summary>What is playing. Called again whenever any of it changes.</summary>
    public void Show(Uri? cover, string title, string byline, CoverColours colours)
    {
        // A new song while open loads like any other cover.
        if (!_isNew && _art.Cover != cover) (_under.Source, _art.ShowsLoading) = (null, true);
        _isNew = false;
        _art.Cover = cover;
        _title.Text = title;
        _byline.Text = byline;
        if (_colours == colours) return;
        _colours = colours;
        _back.Background = Ui.Brush(MainColour.Shade(colours.Main, 0.3));
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        var turn = ++_turn;
        IsHitTestVisible = false;
        var batch = ElementCompositionPreview.GetElementVisual(this).Compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        Animate(false, ActualWidth);
        // Not hidden if it was opened again on the way out.
        batch.Completed += (_, _) => { if (turn == _turn) Visibility = Visibility.Collapsed; };
        batch.End();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Place(double width, double height)
    {
        var side = Side(width, height);
        _frame.Width = _frame.Height = side;
        _words.Margin = new Thickness(80, Above + side + 24, 80, 0);
    }

    private static double Side(double width, double height) => Math.Max(1, Math.Min(height - Above - Below, width - 200));

    private void Animate(bool isOpening, double width)
    {
        var side = _frame.Width;
        var away = new Vector3((float)(_from.X - (width - side) / 2), (float)(_from.Y - Above), 0);
        var small = (float)(_from.Width / side);
        var time = isOpening ? ZoomIn : ZoomOut;

        var visual = ElementCompositionPreview.GetElementVisual(_frame);
        var compositor = visual.Compositor;
        var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0), new Vector2(0, 1));

        var move = compositor.CreateVector3KeyFrameAnimation();
        move.InsertKeyFrame(0, isOpening ? away : Vector3.Zero);
        move.InsertKeyFrame(1, isOpening ? Vector3.Zero : away, ease);
        move.Duration = time;
        visual.StartAnimation("Translation", move);

        var grow = compositor.CreateVector3KeyFrameAnimation();
        var shrunk = new Vector3(small, small, 1);
        grow.InsertKeyFrame(0, isOpening ? shrunk : Vector3.One);
        grow.InsertKeyFrame(1, isOpening ? Vector3.One : shrunk, ease);
        grow.Duration = time;
        visual.StartAnimation("Scale", grow);

        // The cover stays solid until the very end of the way out. The words arrive after it and leave before it.
        if (isOpening) Fade(_frame, 1, 1, 1, 1);
        else Fade(_frame, 1, 0, 0.8f, 1);
        Fade(_back, isOpening ? 0 : 1, isOpening ? 1 : 0, 0, 1);
        foreach (var element in new UIElement[] { _words, _close })
        {
            if (isOpening) Fade(element, 0, 1, 0.4f, 1);
            else Fade(element, 1, 0, 0, 0.5f);
        }

        // Holds the first value until the change starts, and the last after it ends. Times are parts of the whole.
        void Fade(UIElement element, float first, float last, float starts, float ends)
        {
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, first);
            if (starts > 0) fade.InsertKeyFrame(starts, first);
            fade.InsertKeyFrame(ends, last);
            if (ends < 1) fade.InsertKeyFrame(1, last);
            fade.Duration = time;
            ElementCompositionPreview.GetElementVisual(element).StartAnimation("Opacity", fade);
        }
    }

    private static TextBlock Line(double size, double opacity) => new()
    {
        FontSize = size, Opacity = opacity, TextAlignment = TextAlignment.Center,
    };
}
