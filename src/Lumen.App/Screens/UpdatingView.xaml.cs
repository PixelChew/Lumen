using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

/// <summary>Shown for a few seconds before Lumen closes and the new version opens.</summary>
public sealed partial class UpdatingView : UserControl
{
    public UpdatingView() => InitializeComponent();
}
