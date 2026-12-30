using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Lumen.App.Theming;

/// <summary>
/// Windows-only feature: keeps WinUI 3 visual and control types inspected or cast by the theming engine alive under Native AOT.
/// </summary>
internal static class ThemeKeptTypes
{
    private const DynamicallyAccessedMemberTypes Makers =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors;

    [ModuleInitializer]
    [DynamicDependency(Makers, typeof(Border))]
    [DynamicDependency(Makers, typeof(Rectangle))]
    [DynamicDependency(Makers, typeof(Microsoft.UI.Xaml.Shapes.Path))]
    [DynamicDependency(Makers, typeof(PathGeometry))]
    [DynamicDependency(Makers, typeof(PathFigure))]
    [DynamicDependency(Makers, typeof(LineSegment))]
    [DynamicDependency(Makers, typeof(BezierSegment))]
    [DynamicDependency(Makers, typeof(QuadraticBezierSegment))]
    [DynamicDependency(Makers, typeof(StackPanel))]
    [DynamicDependency(Makers, typeof(TextBlock))]
    [DynamicDependency(Makers, typeof(SelectorBar))]
    [DynamicDependency(Makers, typeof(SelectorBarItem))]
    [DynamicDependency(Makers, typeof(LinearGradientBrush))]
    [DynamicDependency(Makers, typeof(RadialGradientBrush))]
    [DynamicDependency(Makers, typeof(ImageBrush))]
    [DynamicDependency(Makers, typeof(Canvas))]
    [DynamicDependency(Makers, typeof(GridView))]
    [DynamicDependency(Makers, typeof(UserControl))]
    [DynamicDependency(Makers, typeof(InfoBar))]
    [DynamicDependency(Makers, typeof(ContentDialog))]
    [DynamicDependency(Makers, typeof(FlipView))]
    [DynamicDependency(Makers, typeof(ScrollViewer))]
    [DynamicDependency(Makers, typeof(Flyout))]
    [DynamicDependency(Makers, typeof(FlyoutPresenter))]
    [DynamicDependency(Makers, typeof(ToggleButton))]
    internal static void Keep() { }
}
