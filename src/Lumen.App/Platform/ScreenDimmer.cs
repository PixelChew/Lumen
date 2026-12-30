using Lumen.Presentation.Look;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Windows.Devices.Sensors;

namespace Lumen.App.Platform;

/// <summary>
/// Darkens an untouched screen. The light sensor decides how much. The first touch only brightens it again.
/// It is a popup, so it also covers open panels.
/// </summary>
internal sealed class ScreenDimmer
{
    private readonly FrameworkElement _root;
    private readonly TimeSpan _after;
    private readonly LightSensor? _sensor;
    private readonly Border _shade;
    private readonly Popup _popup;
    private bool _isWaking;

    public event EventHandler<bool>? DimmedChanged;

    public ScreenDimmer(FrameworkElement root, TimeSpan? after)
    {
        (_root, _after) = (root, after ?? Dimming.After);
        try { _sensor = LightSensor.GetDefault(); }
        catch (Exception) { _sensor = null; }
        _shade = new Border { Background = new SolidColorBrush(Colors.Black), OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(600) } };
        _shade.PointerPressed += (_, e) =>
        {
            // The shade stays until the finger lifts, so the touch cannot reach a light.
            _isWaking = _shade.CapturePointer(e.Pointer);
            _shade.Opacity = 0;
            e.Handled = true;
            if (!_isWaking) Wake();
        };
        _shade.PointerReleased += (_, e) => { e.Handled = true; Wake(); };
        _shade.PointerCanceled += (_, _) => Wake();
        _shade.PointerCaptureLost += (_, _) => Wake();
        _popup = new Popup { Child = _shade };
        root.SizeChanged += (_, e) => (_shade.Width, _shade.Height) = (e.NewSize.Width, e.NewSize.Height);
    }

    /// <summary>Called once a second.</summary>
    public void Check(bool isAllowed)
    {
        if (_isWaking) return;
        if (!isAllowed || Idle.Time() < _after)
        {
            if (_popup.IsOpen) Wake();
            return;
        }
        if (!_popup.IsOpen)
        {
            _popup.XamlRoot = _root.XamlRoot;
            (_shade.Width, _shade.Height) = (_root.ActualWidth, _root.ActualHeight);
            _shade.Opacity = 0;
            _popup.IsOpen = true;
            DimmedChanged?.Invoke(this, true);
        }
        double? lux;
        try { lux = _sensor?.GetCurrentReading()?.IlluminanceInLux; }
        catch (Exception) { lux = null; }
        _shade.Opacity = 1 - Dimming.Brightness(lux);
    }

    private void Wake()
    {
        var wasOpen = _popup.IsOpen;
        _isWaking = false;
        _popup.IsOpen = false;
        if (wasOpen) DimmedChanged?.Invoke(this, false);
    }
}
