using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Lumen.App.Screens;

internal static class DialogUi
{
    private const double TouchHeight = 44;

    /// <summary>Windows makes dialog buttons for a mouse. A wall panel needs taller ones.</summary>
    public static void ForTouch(ContentDialog dialog) => dialog.Loaded += (_, _) => Grow(dialog);

    private static void Grow(DependencyObject from)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is Button { Name: "PrimaryButton" or "SecondaryButton" or "CloseButton" } button) button.MinHeight = TouchHeight;
            else Grow(child);
        }
    }
}