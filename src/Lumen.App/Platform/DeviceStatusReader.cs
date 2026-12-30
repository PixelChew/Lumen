using System.Runtime.InteropServices;
using Lumen.Presentation;
using Windows.Networking.Connectivity;
using Windows.System.Power;

namespace Lumen.App.Platform;

/// <summary>Battery and Wi-Fi from Windows. Signal strength has no event, so it is also read once a minute.</summary>
internal sealed partial class DeviceStatusReader : IDeviceStatus
{
    public DeviceStatusReader()
    {
        // These only say when to read again. Lumen also reads on every tick of the clock.
        PowerManager.RemainingChargePercentChanged += Raise;
        PowerManager.BatteryStatusChanged += Raise;
        PowerManager.PowerSupplyStatusChanged += Raise;
        NetworkInformation.NetworkStatusChanged += _ => Raise(null, null!);
    }

    public event EventHandler? Changed;

    public DeviceStatus Read()
    {
        // Asked of Windows directly. The Windows App SDK can report no battery on a tablet that has one.
        var (battery, charging) = GetSystemPowerStatus(out var power)
            ? DeviceStatus.FromWindowsPower(power.BatteryFlag, power.BatteryLifePercent)
            : (null, false);
        var (wifi, network) = ReadWifi();
        return new DeviceStatus(wifi, battery, charging, network);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public uint BatteryLifeTime;
        public uint BatteryFullLifeTime;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemPowerStatus(out SystemPowerStatus status);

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
