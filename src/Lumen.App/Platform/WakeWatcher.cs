using Microsoft.Windows.System.Power;

namespace Lumen.App.Platform;

/// <summary>
/// Tells the app when the Surface wakes. It uses modern standby, where the screen coming on is the
/// dependable sign, so both that and a resume are watched.
/// </summary>
internal sealed class WakeWatcher : IDisposable
{
    private readonly Action _woke;
    private bool _wasOff;

    public WakeWatcher(Action woke)
    {
        _woke = woke;
        PowerManager.DisplayStatusChanged += OnDisplay;
        PowerManager.SystemSuspendStatusChanged += OnSuspend;
    }

    public void Dispose()
    {
        PowerManager.DisplayStatusChanged -= OnDisplay;
        PowerManager.SystemSuspendStatusChanged -= OnSuspend;
    }

    private void OnDisplay(object? sender, object args)
    {
        var status = PowerManager.DisplayStatus;
        // Dimming and brightening again is not a wake.
        if (status == DisplayStatus.Off) _wasOff = true;
        else if (status == DisplayStatus.On && _wasOff)
        {
            _wasOff = false;
            _woke();
        }
    }

    private void OnSuspend(object? sender, object args)
    {
        if (PowerManager.SystemSuspendStatus is SystemSuspendStatus.AutoResume or SystemSuspendStatus.ManualResume) _woke();
    }
}
