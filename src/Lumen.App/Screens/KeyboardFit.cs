using Lumen.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI.ViewManagement;

namespace Lumen.App.Screens;

/// <summary>Keeps a dialog above the touch keyboard. Windows leaves it in the middle of the window, under the keys.</summary>
internal sealed class KeyboardFit
{
    private const double Edge = 8;
    /// <summary>The part of the window taken to be free when Windows does not say how tall the keyboard is.</summary>
    private const double GuessedRoom = 0.5;

    private readonly ContentDialog _dialog;
    private readonly Action<double?> _fit;
    private InputPane? _keyboard;

    /// <param name="fit">Told the height there is room for, or null once the keyboard has gone.</param>
    public KeyboardFit(ContentDialog dialog, IEnumerable<Control> boxes, Action<double?> fit)
    {
        (_dialog, _fit) = (dialog, fit);
        // A tap is what brings the keyboard up, also in a box that already has the focus.
        foreach (var box in boxes) box.AddHandler(UIElement.TappedEvent, new TappedEventHandler((_, _) => Up()), true);
        dialog.Opened += (_, _) => Watch();
        dialog.Closed += (_, _) => Stop();
    }

    private void Watch()
    {
        try
        {
            var window = Microsoft.UI.Win32Interop.GetWindowFromWindowId(_dialog.XamlRoot.ContentIslandEnvironment.AppWindowId);
            _keyboard = InputPaneInterop.GetForWindow(window);
            _keyboard.Showing += OnShowing;
            _keyboard.Hiding += OnHiding;
        }
        catch (Exception e) { Log.Warning("App", "Could not watch the touch keyboard", e); }
    }

    private void Stop()
    {
        if (_keyboard is null) return;
        _keyboard.Showing -= OnShowing;
        _keyboard.Hiding -= OnHiding;
        _keyboard = null;
    }

    private void OnShowing(InputPane sender, InputPaneVisibilityEventArgs args) => _dialog.DispatcherQueue.TryEnqueue(Up);
    private void OnHiding(InputPane sender, InputPaneVisibilityEventArgs args) => _dialog.DispatcherQueue.TryEnqueue(Down);

    private void Up()
    {
        if (Card(_dialog) is not { } card) return;
        var height = _dialog.XamlRoot.Size.Height;
        var covered = _keyboard?.OccludedRect.Height ?? 0;
        var room = covered > 0 && covered < height ? height - covered : height * GuessedRoom;
        card.VerticalAlignment = VerticalAlignment.Top;
        card.Margin = new Thickness(0, Edge, 0, 0);
        _fit(room - 2 * Edge);
    }

    private void Down()
    {
        if (Card(_dialog) is not { } card) return;
        card.VerticalAlignment = VerticalAlignment.Center;
        card.Margin = new Thickness(0);
        _fit(null);
    }

    /// <summary>The box that is seen. The dialog itself covers the whole window.</summary>
    private static FrameworkElement? Card(DependencyObject from)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is FrameworkElement { Name: "BackgroundElement" } card) return card;
            if (Card(child) is { } found) return found;
        }
        return null;
    }
}
