using System.ComponentModel;
using Lumen.Presentation.Lights;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Controls;

/// <summary>One disc for each light in a group. Tapping one switches just that light. They shrink to fit, and past ten they use a second row.</summary>
public sealed partial class LightDiscs : Canvas
{
    private const int OneRow = 10;
    private const double Gap = 0.16;

    public static readonly DependencyProperty TileProperty = DependencyProperty.Register(nameof(Tile), typeof(TileViewModel), typeof(LightDiscs),
        new PropertyMetadata(null, static (sender, e) =>
        {
            var discs = (LightDiscs)sender;
            // Another tile's lights must not fade into this one's.
            discs.Children.Clear();
            discs.Use((TileViewModel?)e.OldValue);
        }));

    private bool _isListening;

    public LightDiscs()
    {
        Loaded += (_, _) => Use(null);
        Unloaded += (_, _) => Stop(Tile);
        SizeChanged += (_, _) => Draw();
    }

    public TileViewModel? Tile { get => (TileViewModel?)GetValue(TileProperty); set => SetValue(TileProperty, value); }

    private void Use(TileViewModel? old)
    {
        Stop(old);
        if (Tile is not null && !_isListening)
        {
            Tile.PropertyChanged += OnTile;
            _isListening = true;
        }
        Draw();
    }

    private void Stop(TileViewModel? tile)
    {
        if (!_isListening || tile is null) return;
        tile.PropertyChanged -= OnTile;
        _isListening = false;
    }

    private void OnTile(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TileViewModel.Discs) or nameof(TileViewModel.Size)) Draw();
    }

    // The circles are kept and updated, so each one can fade as its light changes.
    private void Draw()
    {
        if (Tile is not { IsGroup: true } tile || ActualWidth <= 0)
        {
            Children.Clear();
            return;
        }
        var discs = tile.Discs;
        var rows = discs.Count > OneRow ? 2 : 1;
        var across = (int)Math.Ceiling(discs.Count / (double)rows);
        var full = TileMetrics.Circle(tile.Size);
        var size = Math.Min(rows == 1 ? full : full * 0.6, ActualWidth / (across + Gap * (across - 1)));
        var step = size * (1 + Gap);
        while (Children.Count > discs.Count) Children.RemoveAt(Children.Count - 1);
        while (Children.Count < discs.Count)
        {
            var added = new Grid { Background = new SolidColorBrush(Colors.Transparent), Tag = Children.Count };
            added.Children.Add(new LightIcon());
            Children.Add(added);
        }
        for (var i = 0; i < discs.Count; i++)
        {
            var disc = (Grid)Children[i];
            (disc.Width, disc.Height) = (size, size);
            var icon = (LightIcon)disc.Children[0];
            (icon.GlyphSize, icon.Look) = (size * 0.42, discs[i]);
            SetLeft(disc, i % across * step);
            SetTop(disc, i / across * step);
        }
    }
}
