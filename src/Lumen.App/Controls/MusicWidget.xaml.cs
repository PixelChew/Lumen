using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>The music on Home, beside the weather.</summary>
public sealed partial class MusicWidget : UserControl
{
    public MusicWidget()
    {
        InitializeComponent();
        Loaded += (_, _) => Shell.Current?.StyleNewCard(this);
    }

    public MusicViewModel Music { get; } = Shell.Current!.Model.Music;

    public void SetEditing(bool isEditing) => Open.Visibility = Ui.Hide(isEditing);

    private void OnOpen(object sender, RoutedEventArgs e) => Shell.Current?.Model.OpenPage(AppPage.Music);
}
