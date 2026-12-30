using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

public sealed partial class ChooseLightsDialog : ContentDialog
{
    public ChooseLightsDialog(ChooseLightsViewModel choose)
    {
        Choose = choose;
        InitializeComponent();
    }

    public ChooseLightsViewModel Choose { get; }

    private void OnCheck(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        if (box.Tag is LightChoice choice) choice.IsPinned = box.IsChecked == true;
    }
}
