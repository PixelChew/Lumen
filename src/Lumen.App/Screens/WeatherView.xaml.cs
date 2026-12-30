using System.ComponentModel;
using Lumen.App.Controls;
using Lumen.Core.Theming;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Screens;

public sealed partial class WeatherView : UserControl
{
    public WeatherView()
    {
        InitializeComponent();
        Loaded += (_, _) => { Weather.PropertyChanged += OnWeather; Paint(); };
        Unloaded += (_, _) => Weather.PropertyChanged -= OnWeather;
    }

    public AppViewModel App { get; } = Shell.Current!.Model;
    public WeatherViewModel Weather => App.Weather;
    public FrameworkElement TourPlace => Now;

    public string EmptyText(bool hasPlace, bool isFailed) => isFailed ? "Weather unavailable" : hasPlace ? "No forecast yet" : "No location set";

    private bool _isTinted;
    private ElementTheme _tintedTheme = ElementTheme.Dark;

    public void SetTintedStyle(bool tinted, ElementTheme theme)
    {
        _isTinted = tinted;
        _tintedTheme = theme;
        ShowSurface();
    }

    private WeatherCardPaint? _paint;

    /// <summary>Draws the top card from the theme's own settings. Null puts everything back.</summary>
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
        paint.AddFrame(Now, isHalf: false);
        paint.InkText(NowCondition, RainValue, WindValue, EmptyLabel);
        paint.InkQuiet(NowHighLow, RainLabel, WindLabel);
        paint.InkIcons(NowIcon);
        paint.StyleValue(NowRow, NowTemperature);
        paint.AddDivider(NowForecast, new Border { Width = 1, Margin = new Thickness(0, 34, 330, 34), HorizontalAlignment = HorizontalAlignment.Right });
        paint.StyleRow(HourlyRow, new WeatherValueCell(new Thickness(10, 2, 10, 3), 58, IsOnCard: false));
        paint.StyleRow(DailyRow, new WeatherValueCell(new Thickness(12, 3, 12, 4), 64, IsOnCard: false));
    }

    private void ShowSurface()
    {
        Scene.Visibility = Ui.Hide(_isTinted || _paint is not null);
        Now.Background = _paint is not null ? _paint.Fill : _isTinted ? (Brush)Application.Current.Resources["CardBrush"] : null;
        if (_paint is not null)
            Now.RequestedTheme = _paint.Theme;
        else if (_isTinted)
            Now.RequestedTheme = _tintedTheme;
        else
            Paint();
    }

    private void OnWeather(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WeatherViewModel.Sky) or nameof(WeatherViewModel.IsNight) or nameof(WeatherViewModel.IsSunset)) Paint();
    }

    private void Paint()
    {
        if (_paint is not null) return;
        if (_isTinted)
        {
            Now.RequestedTheme = _tintedTheme;
            return;
        }
        Scene.Show(Weather.Sky, Weather.IsNight, Weather.IsSunset);
        Now.RequestedTheme = WeatherScene.IsPale(Weather.Sky, Weather.IsNight) ? ElementTheme.Light : ElementTheme.Dark;
    }
}
