using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;

namespace Lumen.App;

/// <summary>
/// WinUI hands back many objects as a base type, and the code then asks what they really are.
/// Native AOT drops types that are only made in XAML, so that question silently answers "no".
/// Without this the light tiles lose their size. Add any WinUI type that is checked or cast to here.
/// </summary>
internal static class KeptTypes
{
    private const DynamicallyAccessedMemberTypes Makers =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors;

    [ModuleInitializer]
    [DynamicDependency(Makers, typeof(ItemsWrapGrid))]
    [DynamicDependency(Makers, typeof(VariableSizedWrapGrid))]
    [DynamicDependency(Makers, typeof(ItemsPanelTemplate))]
    [DynamicDependency(Makers, typeof(GridViewItem))]
    [DynamicDependency(Makers, typeof(ListViewItem))]
    [DynamicDependency(Makers, typeof(ItemsStackPanel))]
    [DynamicDependency(Makers, typeof(FlipViewItem))]
    [DynamicDependency(Makers, typeof(Grid))]
    [DynamicDependency(Makers, typeof(Button))]
    [DynamicDependency(Makers, typeof(CheckBox))]
    [DynamicDependency(Makers, typeof(FontIcon))]
    [DynamicDependency(Makers, typeof(Ellipse))]
    [DynamicDependency(Makers, typeof(Controls.LightIcon))]
    [DynamicDependency(Makers, typeof(ScrollViewer))]
    [DynamicDependency(Makers, typeof(Slider))]
    [DynamicDependency(Makers, typeof(Thumb))]
    [DynamicDependency(Makers, typeof(Style))]
    [DynamicDependency(Makers, typeof(SolidColorBrush))]
    [DynamicDependency(Makers, typeof(AcrylicBrush))]
    [DynamicDependency(Makers, typeof(BitmapImage))]
    [DynamicDependency(Makers, typeof(FlyoutPresenter))]
    internal static void Keep() { }
}
