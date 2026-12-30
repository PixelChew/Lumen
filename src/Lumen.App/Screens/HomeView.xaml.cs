using System.ComponentModel;
using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

public sealed partial class HomeView : UserControl
{
    public static readonly DependencyProperty HomeProperty = DependencyProperty.Register(nameof(Home), typeof(HomeViewModel),
        typeof(HomeView), new PropertyMetadata(null, static (sender, e) => ((HomeView)sender).Use((HomeViewModel?)e.OldValue)));

    public HomeView()
    {
        InitializeComponent();
        Loaded += (_, _) => Use(Home);
        Unloaded += (_, _) => { if (Home is { } home) home.PropertyChanged -= OnHome; };
    }

    public HomeViewModel Home
    {
        get => (HomeViewModel)GetValue(HomeProperty);
        set => SetValue(HomeProperty, value);
    }

    /// <summary>The weather gives up some height to the battery warning.</summary>
    public double WeatherHeight(bool hasWarning) => hasWarning ? 149 : 171;

    /// <summary>The Edit Home tools leave room for "Good evening". A longer greeting steps down to fit beside them.</summary>
    public double GreetingSize(string greeting, bool isEditing) => isEditing && greeting.Length > 12 ? 58 : 68;

    private void Use(HomeViewModel? old)
    {
        if (old is not null) old.PropertyChanged -= OnHome;
        if (Home is null || Shell.Current is not { } shell) return;
        Home.PropertyChanged += OnHome;
        Weather.Weather = Home.Weather;
        Tiles.Show(shell.Model, Home);
        Arrange();
    }

    private void OnHome(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(HomeViewModel.IsWeatherShown) or nameof(HomeViewModel.IsMusicShown) or nameof(HomeViewModel.IsEditing)) Arrange();
    }

    /// <summary>Weather and music share the row. Either one alone takes all of it.</summary>
    private void Arrange()
    {
        var (weather, music) = (Home.IsWeatherShown, Home.IsMusicShown);
        Row.Visibility = Ui.Show(weather || music);
        Weather.Visibility = Ui.Show(weather);
        Music.Visibility = Ui.Show(music);
        Weather.SetHalf(music);
        Weather.SetEditing(Home.IsEditing);
        Music.SetEditing(Home.IsEditing);
        Grid.SetColumnSpan(Weather, music ? 1 : 2);
        Grid.SetColumn(Music, weather ? 1 : 0);
        Grid.SetColumnSpan(Music, weather ? 1 : 2);
    }
}
