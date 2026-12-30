using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

public sealed partial class MusicView : UserControl
{
    public MusicView() => InitializeComponent();

    public MusicViewModel Music { get; } = Shell.Current!.Model.Music;
    public FrameworkElement TourPlace => Music.HasMusic ? Playing : Empty;

    private bool _isPanelShown;

    /// <summary>The controls while they sit on a card. Null when they are straight on the page.</summary>
    internal FrameworkElement? CardContent => _isPanelShown ? Side : null;

    /// <summary>Puts a card behind the controls. They move closer together, so all of them fit inside it at the same height.</summary>
    public void SetPanel(bool isShown)
    {
        if (isShown == _isPanelShown) return;
        _isPanelShown = isShown;
        SideCard.Visibility = Ui.Show(isShown);
        Playing.ColumnSpacing = isShown ? 17 : 40;
        Side.Padding = isShown ? new Thickness(22, 18, 22, 14) : new Thickness(0);
        Song.Margin = new Thickness(0, isShown ? 56 : 64, 0, 0);
        Seek.Margin = new Thickness(4, isShown ? 144 : 154, 4, 0);
        SeekAt.Margin = SeekEnd.Margin = new Thickness(0, isShown ? 196 : 206, 0, 0);
        PlayButtons.Margin = new Thickness(0, isShown ? 230 : 244, 0, 0);
        VolumeRow.Margin = new Thickness(0, isShown ? 350 : 374, 0, 0);
    }

    private void OnCover(object sender, RoutedEventArgs e) => Shell.Current?.OpenAlbumArt(Art);

    public string EmptyTitle(bool isFailed) => isFailed ? "Couldn't connect to YouTube Music" : "Nothing playing";
    public string EmptyDetail(bool isFailed) => isFailed ? "Retrying every 30 minutes" : "Start playing on YouTube Music";
}
