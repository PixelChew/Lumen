using Lumen.Presentation.Lights;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Controls;

/// <summary>What one light looks like. Taps, ticks and dragging belong to the native grid around it.</summary>
public sealed partial class TileView : UserControl
{
    public static readonly DependencyProperty TileProperty =
        DependencyProperty.Register(nameof(Tile), typeof(TileViewModel), typeof(TileView), new PropertyMetadata(null));

    public TileView()
    {
        InitializeComponent();
        Loaded += (_, _) => Shell.Current?.StyleNewCard(this);
    }

    public TileViewModel Tile
    {
        get => (TileViewModel)GetValue(TileProperty);
        set => SetValue(TileProperty, value);
    }

    public bool IsLoading(string status) => status.Length == 0;

    public Brush Fill(bool isOn, bool hasProblem) =>
        (Brush)Application.Current.Resources[hasProblem ? "ProblemBrush" : isOn ? "CardBrush" : "OffBrush"];
}
