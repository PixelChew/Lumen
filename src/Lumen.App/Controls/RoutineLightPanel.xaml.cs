using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>On or off, brightness and colour for one light in the routine editor. The real light does not change.</summary>
public sealed partial class RoutineLightPanel : UserControl
{
    private RoutineLightChoice? _light;

    public RoutineLightPanel() => InitializeComponent();

    public RoutineLightChoice? Light
    {
        get => _light;
        set
        {
            _light = value;
            // A light that has never been read has nothing to change.
            Body.Visibility = Ui.Show(value is { CanChange: true });
            Colours.Controls = value?.Controls;
            Bindings.Update();
        }
    }

    private void OnPower(object sender, RoutedEventArgs e)
    {
        // Also raised when the switch only follows the light.
        if (_light is { } light && light.Controls.IsOn != Power.IsOn) light.Controls.TogglePower();
    }
}
