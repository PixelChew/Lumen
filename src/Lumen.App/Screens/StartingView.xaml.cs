using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>Shown while Lumen signs in and finds the lights.</summary>
public sealed partial class StartingView : UserControl
{
    public StartingView() => InitializeComponent();

    public AppViewModel Model { get; } = Shell.Current!.Model;
    public Microsoft.UI.Xaml.Visibility HasText(string text) => Ui.Show(text.Length > 0);
}
