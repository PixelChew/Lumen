using System.ComponentModel;
using Lumen.App.Theming;
using Lumen.Core.Theming;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Controls;

/// <summary>The weather on Home. It takes half the row while music shares it.</summary>
public sealed partial class WeatherWidget : UserControl
{
    private WeatherViewModel? _weather;

    public WeatherWidget()
    {
        InitializeComponent();
        Loaded += (_, _) => Listen(_weather);
        Unloaded += (_, _) => Listen(null);
    }

    public WeatherViewModel? Weather
    {
        get => _weather;
        set
        {
            Listen(null);
            _weather = value;
            Bindings.Update();
            Listen(value);
        }
    }

    public void SetHalf(bool isHalf)
    {
        (Whole.Visibility, Half.Visibility) = (Ui.Hide(isHalf), Ui.Show(isHalf));
        _paint?.FitFrame(isHalf);
    }

    public void SetEditing(bool isEditing) => (Edge.Visibility, Open.Visibility) = (Ui.Show(isEditing), Ui.Hide(isEditing));

    private bool _isTinted;
    private ElementTheme _tintedTheme = ElementTheme.Dark;

    public void SetTintedStyle(bool tinted, ElementTheme theme)
    {
        _isTinted = tinted;
        _tintedTheme = theme;
        ShowSurface();
    }

    private WeatherCardPaint? _paint;

    /// <summary>Draws the card from the theme's own settings. Null puts everything back.</summary>
    public void SetCustomStyle(WeatherCardTheme? card, FontFamily? displayFont)
    {
        if (card is null && _paint is null) return;
        var isPale = card is not null && WeatherCardPaint.IsPaleCard(card, ActualTheme);
        if (card is null || _paint?.IsSame(card, displayFont, isPale) != true)
        {
            _paint?.Undo();
            _paint = card is null ? null : new WeatherCardPaint(card, displayFont, isPale);
            if (_paint is not null) Decorate(_paint);
        }
        ShowSurface();
        // The theme's text pass runs straight after this and may change the font.
        if (_paint is not null) DispatcherQueue.TryEnqueue(() => _paint?.KeepFont());
    }

    private void Decorate(WeatherCardPaint paint)
    {
        paint.AddFrame(Card, Half.Visibility == Visibility.Visible);
        paint.InkText(WholeCondition, HalfCondition);
        paint.InkQuiet(WholeHighLow, HalfHighLow);
        paint.InkIcons(WholeIcon, HalfIcon);
        paint.StyleValue(WholeNow, WholeTemperature);
        paint.StyleValue(HalfNow, HalfTemperature);
        if (paint.IsSnug)
        {
            // The hours sit closer together, clear of the frame and the divider.
            paint.Move(WholeNow, new Thickness(Math.Max(20, paint.FrameDepth + 10), 0, 0, 0));
            paint.Move(WholeHours, new Thickness(0, 0, 10, 0));
            paint.Move(HalfHours, new Thickness(0, 0, 0, 11));
        }
        var inset = Math.Max(18, paint.FrameDepth + 6);
        paint.AddDivider(Whole, new Border { Width = 1, Margin = new Thickness(0, inset, 583, inset), HorizontalAlignment = HorizontalAlignment.Right });
        paint.AddDivider(Half, new Border { Height = 1, Margin = new Thickness(16, 0, 16, 92), VerticalAlignment = VerticalAlignment.Bottom });
        paint.StyleRow(WholeHours, new WeatherValueCell(new Thickness(10, 3, 10, 4), 60, IsOnCard: true, Width: 114, Spacing: 9));
        paint.StyleRow(HalfHours, new WeatherValueCell(new Thickness(8, 0, 8, 2), 50, IsOnCard: true, Width: 85, Spacing: 1));
    }

    private void ShowSurface()
    {
        Scene.Visibility = Ui.Hide(_isTinted || _paint is not null);
        Card.Background = _paint is not null ? _paint.Fill : _isTinted ? (Brush)Application.Current.Resources["CardBrush"] : null;
        if (_paint is not null)
            Card.RequestedTheme = _paint.Theme;
        else if (_isTinted)
            Card.RequestedTheme = _tintedTheme;
        else
            Paint();
    }

    private void OnOpen(object sender, RoutedEventArgs e) => Shell.Current?.Model.OpenPage(AppPage.Weather);

    private void Listen(WeatherViewModel? weather)
    {
        if (_weather is not null) _weather.PropertyChanged -= OnWeather;
        if (weather is null) return;
        weather.PropertyChanged += OnWeather;
        Paint();
    }

    private void OnWeather(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WeatherViewModel.Sky) or nameof(WeatherViewModel.IsNight) or nameof(WeatherViewModel.IsSunset)) Paint();
    }

    private void Paint()
    {
        if (_paint is not null || _weather is not { } w) return;
        if (_isTinted)
        {
            Card.RequestedTheme = _tintedTheme;
            return;
        }
        Scene.Show(w.Sky, w.IsNight, w.IsSunset);
        Card.RequestedTheme = WeatherScene.IsPale(w.Sky, w.IsNight) ? ElementTheme.Light : ElementTheme.Dark;
    }
}

/// <summary>How the temperature in one hour or day is boxed. Width and Spacing fit the column to a snug card.</summary>
internal sealed record WeatherValueCell(Thickness Padding, double MinWidth, bool IsOnCard, double Width = 0, double Spacing = 0);

/// <summary>Draws a weather card from a theme's settings. Each setting works alone, and Undo puts back all it changed.</summary>
internal sealed class WeatherCardPaint
{
    // An hour or a day is its name, its icon, then its temperature.
    private const int ValuePlace = 2;

    private readonly WeatherCardTheme _card;
    private readonly FontFamily? _font;
    private readonly bool _isPale;
    private readonly double _radius = CardRadius;
    private readonly Brush? _text, _quiet, _icon, _sun, _box;
    private readonly HashSet<StackPanel> _styled = [];
    private readonly List<(TextBlock Text, double Size)> _values = [];
    private readonly List<Action> _undo = [];
    private Border? _innerLine;

    public WeatherCardPaint(WeatherCardTheme card, FontFamily? font, bool isPale)
    {
        (_card, _font, _isPale) = (card, font, isPale);
        _text = Brush(card.Text);
        _quiet = Brush(card.QuietText);
        _icon = Brush(card.Icon);
        _sun = Brush(card.SunIcon);
        _box = Brush(card.ValueBox);
        Fill = Brush(card.Fill) ?? (Brush)Application.Current.Resources["CardBrush"];
        FrameDepth = BorderDepth + (card.InnerLine is null ? 0 : card.InnerLineInset + 1);
    }

    public Brush Fill { get; }
    public ElementTheme Theme => _isPale ? ElementTheme.Light : ElementTheme.Dark;

    /// <summary>How far the border and inner line reach in from the edge.</summary>
    public double FrameDepth { get; }

    /// <summary>Whether a frame, divider or boxes need the hours to sit closer together.</summary>
    public bool IsSnug => (_card.Border ?? _card.InnerLine ?? _card.Divider ?? _card.ValueBox) is not null;

    private double BorderDepth => _card.Border is null ? 0 : _card.BorderThickness;
    private static double CardRadius => ((CornerRadius)Application.Current.Resources["CardCornerRadius"]).TopLeft;

    /// <summary>Whether the card needs dark text. A see-through card goes by the page around it.</summary>
    public static bool IsPaleCard(WeatherCardTheme card, ElementTheme page)
    {
        if (card.Fill is { } fill) return IsSolid(fill) ? IsPale(fill) : page == ElementTheme.Light;
        return Application.Current.Resources["CardBrush"] is SolidColorBrush { Color: var c } && IsSolid(new ThemeRgba(c.A, c.R, c.G, c.B))
            ? IsPale(new ThemeRgba(c.A, c.R, c.G, c.B))
            : page == ElementTheme.Light;
    }

    public bool IsSame(WeatherCardTheme card, FontFamily? font, bool isPale) =>
        _card == card && _font?.Source == font?.Source && _isPale == isPale && _radius == CardRadius
        && (card.Fill is not null || ReferenceEquals(Fill, Application.Current.Resources["CardBrush"]));

    /// <summary>The border and the line inside it, above the card's fill and below its text.</summary>
    public void AddFrame(Grid card, bool isHalf)
    {
        if (_card.Border is null && _card.InnerLine is null) return;
        var frame = new Border
        {
            BorderBrush = Brush(_card.Border), BorderThickness = new Thickness(BorderDepth),
            CornerRadius = new CornerRadius(Math.Max(0, _radius - 1)), IsHitTestVisible = false,
        };
        if (_card.InnerLine is not null)
            frame.Child = _innerLine = new Border { BorderBrush = Brush(_card.InnerLine), BorderThickness = new Thickness(1) };
        FitFrame(isHalf);
        card.Children.Insert(1, frame);
        _undo.Add(() => card.Children.Remove(frame));
    }

    /// <summary>The half card has little room, so its inner line stays near the edge.</summary>
    public void FitFrame(bool isHalf)
    {
        if (_innerLine is null) return;
        var inset = isHalf ? Math.Min(_card.InnerLineInset, Math.Max(1, 9 - BorderDepth)) : _card.InnerLineInset;
        var outer = Math.Max(0, _radius - 1);
        _innerLine.Margin = new Thickness(inset);
        _innerLine.CornerRadius = new CornerRadius(Math.Min(outer, Math.Max(2, outer - BorderDepth - inset)));
    }

    public void AddDivider(Grid on, Border line)
    {
        if (_card.Divider is null) return;
        line.Background = Brush(_card.Divider);
        line.IsHitTestVisible = false;
        on.Children.Insert(0, line);
        _undo.Add(() => on.Children.Remove(line));
    }

    public void Move(FrameworkElement element, Thickness margin)
    {
        var old = element.Margin;
        element.Margin = margin;
        _undo.Add(() => element.Margin = old);
    }

    public void InkText(params ReadOnlySpan<TextBlock> texts)
    {
        foreach (var text in texts) Ink(text, _text);
    }

    /// <summary>Quiet text is the main colour, faded as usual, unless the theme gives it a colour of its own.</summary>
    public void InkQuiet(params ReadOnlySpan<TextBlock> texts)
    {
        foreach (var text in texts)
        {
            Ink(text, _quiet ?? _text);
            if (_quiet is null) continue;
            var old = text.Opacity;
            text.Opacity = 1;
            _undo.Add(() => text.Opacity = old);
        }
    }

    public void InkIcons(params ReadOnlySpan<SkyIcon> icons)
    {
        if (_icon is null && _sun is null) return;
        foreach (var icon in icons)
        {
            icon.SetInk(_icon, _sun);
            _undo.Add(() => icon.SetInk(null, null));
        }
    }

    /// <summary>The temperature now, which has no box.</summary>
    public void StyleValue(StackPanel panel, TextBlock value) => StyleValue(panel, value, _text, null);

    /// <summary>Styles a row of hours or days, including ones the row makes later.</summary>
    public void StyleRow(ItemsRepeater row, WeatherValueCell cell)
    {
        var ink = ValueInk(cell.IsOnCard);
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(row); i++) StyleColumn(VisualTreeHelper.GetChild(row, i), cell, ink);
        row.ElementPrepared += OnPrepared;
        _undo.Add(() => row.ElementPrepared -= OnPrepared);

        void OnPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs e) => StyleColumn(e.Element, cell, ink);
    }

    /// <summary>Puts the display font back on temperatures after the theme's text pass.</summary>
    public void KeepFont()
    {
        foreach (var (text, size) in _values) (text.FontFamily, text.FontSize) = (_font!, size);
    }

    public void Undo()
    {
        for (var i = _undo.Count - 1; i >= 0; i--) _undo[i]();
        _undo.Clear();
        _values.Clear();
        _styled.Clear();
        _innerLine = null;
    }

    // Reused columns keep their style, and their temperature follows the usual text.
    private void StyleColumn(DependencyObject element, WeatherValueCell cell, Brush? ink)
    {
        if (element is not StackPanel panel || panel.Children.Count <= ValuePlace || panel.Children[ValuePlace] is not TextBlock value) return;
        if (!_styled.Add(panel)) return;
        if (cell.IsOnCard)
        {
            if (panel.Children[0] is TextBlock time) InkQuiet(time);
            if (panel.Children[1] is SkyIcon icon) InkIcons(icon);
            if (IsSnug)
            {
                var (width, spacing) = (panel.Width, panel.Spacing);
                (panel.Width, panel.Spacing) = (cell.Width, cell.Spacing);
                _undo.Add(() => (panel.Width, panel.Spacing) = (width, spacing));
            }
        }
        StyleValue(panel, value, ink, _box is null ? null : new Border
        {
            MinWidth = cell.MinWidth, Padding = cell.Padding, HorizontalAlignment = HorizontalAlignment.Center,
            Background = _box, CornerRadius = new CornerRadius(_card.ValueBoxRadius),
        });
    }

    // With a display font, a copy stands in for the usual text, so the theme never records that font as the original.
    private void StyleValue(StackPanel panel, TextBlock value, Brush? ink, Border? box)
    {
        var text = value;
        if (_font is not null)
        {
            text = new TextBlock
            {
                Text = value.Text, FontFamily = _font, FontSize = value.FontSize, FontWeight = value.FontWeight,
                Margin = value.Margin, HorizontalAlignment = value.HorizontalAlignment,
            };
            _values.Add((text, value.FontSize));
            var copy = text;
            var token = value.RegisterPropertyChangedCallback(TextBlock.TextProperty, (_, _) => copy.Text = value.Text);
            _undo.Add(() => value.UnregisterPropertyChangedCallback(TextBlock.TextProperty, token));
        }
        Ink(text, ink);
        if (box is null && ReferenceEquals(text, value)) return;

        var place = panel.Children.IndexOf(value);
        if (place < 0) return;
        panel.Children.RemoveAt(place);
        if (box is not null) box.Child = text;
        panel.Children.Insert(place, box ?? (UIElement)text);
        _undo.Add(() =>
        {
            panel.Children.RemoveAt(place);
            if (box is not null) box.Child = null;
            panel.Children.Insert(place, value);
        });
    }

    private void Ink(TextBlock text, Brush? ink)
    {
        if (ink is null) return;
        text.Foreground = ink;
        _undo.Add(() => text.ClearValue(TextBlock.ForegroundProperty));
    }

    // Off this card, only a box makes the theme's colours safe to read.
    private Brush? ValueInk(bool isOnCard)
    {
        if (_card.ValueBox is not { } box) return isOnCard ? Brush(_card.ValueText) ?? _text : null;
        if (_card.ValueText is { } own) return Brush(own);
        if (!IsSolid(box)) return isOnCard ? _text : null;
        if (_card.Text is { } text && IsPale(text) != IsPale(box)) return _text;
        return new SolidColorBrush(IsPale(box) ? Microsoft.UI.Colors.Black : Microsoft.UI.Colors.White);
    }

    private static bool IsSolid(ThemeRgba colour) => colour.A >= 128;
    private static bool IsPale(ThemeRgba colour) => 0.299 * colour.R + 0.587 * colour.G + 0.114 * colour.B > 140;
    private static SolidColorBrush? Brush(ThemeRgba? colour) => colour is { } c ? new SolidColorBrush(ThemeResourceApplier.ToColor(c)) : null;
}
