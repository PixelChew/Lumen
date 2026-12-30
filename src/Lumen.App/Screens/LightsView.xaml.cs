using Lumen.Presentation.Screens;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Screens;

public sealed partial class LightsView : UserControl
{
    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(nameof(Page), typeof(LightsViewModel),
        typeof(LightsView), new PropertyMetadata(null, static (sender, _) => ((LightsView)sender).Use()));

    public LightsView() => InitializeComponent();

    public LightsViewModel Page
    {
        get => (LightsViewModel)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    private void Use()
    {
        if (Page is not null && Shell.Current is { } shell) Tiles.Show(shell.Model, Page);
    }
}
