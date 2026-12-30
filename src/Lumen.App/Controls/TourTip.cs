using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Lumen.App.Controls;

/// <summary>The native Teaching Tip without its corner X, because the tour has its own Skip button.</summary>
public sealed partial class TourTip : TeachingTip
{
    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("AlternateCloseButton") is Button close) (close.MaxWidth, close.MinWidth, close.Opacity, close.IsTabStop) = (0, 0, 0, false);
    }
}
