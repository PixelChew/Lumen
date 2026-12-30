using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Presentation.Lights;

namespace Lumen.Presentation.Screens;

/// <summary>One stop when swiping sideways.</summary>
public abstract class ScreenViewModel(string title) : ObservableObject
{
    public string Title { get; } = title;
}

/// <summary>A screen with up to six light tiles.</summary>
public abstract partial class TilesScreenViewModel(string title) : ScreenViewModel(title)
{
    public const int TilesPerScreen = 6;

    public ObservableCollection<TileViewModel> Tiles { get; } = [];
    [ObservableProperty] public partial int Columns { get; protected set; } = 3;
    [ObservableProperty] public partial int Rows { get; protected set; } = 2;

    /// <summary>How many columns the tile at this place takes up.</summary>
    public virtual int SpanAt(int index) => 1;

    /// <summary>Changes the list in place, so tiles that stay do not blink.</summary>
    internal void Show(IReadOnlyList<TileViewModel> tiles)
    {
        for (var i = 0; i < tiles.Count; i++)
        {
            var at = Tiles.IndexOf(tiles[i]);
            if (at < 0) Tiles.Insert(i, tiles[i]);
            else if (at != i) Tiles.Move(at, i);
        }
        while (Tiles.Count > tiles.Count) Tiles.RemoveAt(Tiles.Count - 1);
    }
}

public sealed partial class HomeViewModel(WeatherViewModel weather, StatusViewModel status, MusicViewModel music) : TilesScreenViewModel("Home")
{
    public MusicViewModel Music { get; } = music;
    public WeatherViewModel Weather { get; } = weather;
    public StatusViewModel Status { get; } = status;
    [ObservableProperty] public partial string Greeting { get; internal set; } = "";
    [ObservableProperty] public partial string TimeAndDate { get; internal set; } = "";
    [ObservableProperty] public partial bool IsWeatherShown { get; internal set; }
    [ObservableProperty] public partial bool IsMusicShown { get; internal set; }
    [ObservableProperty] public partial bool IsEditing { get; internal set; }

    internal void Resize()
    {
        Columns = Tiles.Count == 4 ? 2 : 3;
        var size = !IsWeatherShown && !IsMusicShown ? TileSize.HomeTall : Status.HasWarning ? TileSize.HomeSmall : TileSize.Home;
        foreach (var tile in Tiles) tile.Size = size;
    }
}

public sealed class LightsViewModel() : TilesScreenViewModel("Lights")
{
    internal void Resize()
    {
        (Columns, Rows, var size) = Tiles.Count switch
        {
            <= 1 => (1, 1, TileSize.Half),
            2 => (2, 1, TileSize.Half),
            3 => (3, 1, TileSize.Tall),
            4 => (2, 2, TileSize.Quad),
            // Two wide tiles over three narrower ones.
            5 => (6, 2, TileSize.Grid),
            _ => (3, 2, TileSize.Grid),
        };
        for (var i = 0; i < Tiles.Count; i++) Tiles[i].Size = Tiles.Count == 5 && i < 2 ? TileSize.Quad : size;
    }

    public override int SpanAt(int index) => Tiles.Count != 5 ? 1 : index < 2 ? 3 : 2;
}

public sealed class WeatherScreenViewModel(WeatherViewModel weather) : ScreenViewModel("Weather")
{
    public WeatherViewModel Weather { get; } = weather;
}

public sealed class MusicScreenViewModel(MusicViewModel music) : ScreenViewModel("Music")
{
    public MusicViewModel Music { get; } = music;
}

public sealed class MoviesScreenViewModel(MoviesViewModel movies) : ScreenViewModel("Movies & TV")
{
    public MoviesViewModel Movies { get; } = movies;
}

public sealed class SystemScreenViewModel(AppViewModel app) : ScreenViewModel("System")
{
    public AppViewModel App { get; } = app;
}
