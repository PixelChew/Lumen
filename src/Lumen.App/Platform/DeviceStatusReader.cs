using Lumen.Presentation;
using Microsoft.Windows.System.Power;
using Windows.Networking.Connectivity;

namespace Lumen.App.Platform;

/// <summary>Battery and Wi-Fi from Windows. Signal strength has no event, so it is also read once a minute.</summary>
internal sealed class DeviceStatusReader : IDeviceStatus
{
    public DeviceStatusReader()
    {
        PowerManager.RemainingChargePercentChanged += Raise;
        PowerManager.BatteryStatusChanged += Raise;
        NetworkInformation.NetworkStatusChanged += _ => Raise(null, null!);
    }

    public event EventHandler? Changed;

    public DeviceStatus Read()
    {
        var battery = PowerManager.BatteryStatus;
        var (wifi, network) = ReadWifi();
        return new DeviceStatus(wifi,
            battery == BatteryStatus.NotPresent ? null : PowerManager.RemainingChargePercent,
            battery == BatteryStatus.Charging, network);
    }

    private static (WifiLevel Level, string? Name) ReadWifi()
    {
        try
        {
            if (NetworkInformation.GetInternetConnectionProfile() is not { } profile) return (WifiLevel.Disconnected, null);
            // A cable has no signal bars.
            return (profile.GetSignalBars() switch { null or >= 4 => WifiLevel.Strong, >= 2 => WifiLevel.Medium, _ => WifiLevel.Weak }, profile.ProfileName);
        }
        catch (Exception)
        {
            // Windows can fail here while the network is changing.
            return (WifiLevel.Disconnected, null);
        }
    }

    private void Raise(object? sender, object args) => Changed?.Invoke(this, EventArgs.Empty);
}
