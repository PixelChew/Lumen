using CommunityToolkit.Mvvm.ComponentModel;
using Lumen.Core;

namespace Lumen.Presentation;

public enum WifiLevel { Disconnected, Weak, Medium, Strong }

public enum BatteryLevel { None, Normal, Low, VeryLow, Charging }

/// <summary>Battery is 0 to 100, or null when there is no battery.</summary>
public sealed record DeviceStatus(WifiLevel Wifi, int? Battery, bool IsCharging, string? Network = null)
{
    /// <summary>Reads the battery flag and percentage that Windows gives in SYSTEM_POWER_STATUS.</summary>
    public static (int? Battery, bool IsCharging) FromWindowsPower(byte flag, byte percent)
    {
        const byte Charging = 8, NoBattery = 128, Unknown = 255;
        // Unknown has every bit set, so it is not read as either. A percentage over 100 is also unknown.
        var known = flag != Unknown;
        if (percent > 100 || (known && (flag & NoBattery) != 0)) return (null, false);
        return (percent, known && (flag & Charging) != 0);
    }
}

public interface IDeviceStatus
{
    DeviceStatus Read();

    /// <summary>May be raised on any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>The Wi-Fi and battery icons, and the battery warning on Home.</summary>
public sealed partial class StatusViewModel : ObservableObject
{
    public const int LowBelow = 30;
    public const int VeryLowBelow = 15;

    [ObservableProperty] public partial WifiLevel Wifi { get; private set; }
    [ObservableProperty] public partial BatteryLevel Battery { get; private set; }
    [ObservableProperty] public partial int BatteryPercent { get; private set; }
    [ObservableProperty] public partial string BatteryText { get; private set; } = "";
    [ObservableProperty] public partial bool HasWarning { get; private set; }
    [ObservableProperty] public partial string WarningTitle { get; private set; } = "";
    [ObservableProperty] public partial string WarningDetail { get; private set; } = "";

    /// <summary>The two rows on System.</summary>
    [ObservableProperty] public partial string NetworkName { get; private set; } = "";
    [ObservableProperty] public partial string NetworkDetail { get; private set; } = "";
    [ObservableProperty] public partial string BatteryDetail { get; private set; } = "";

    private DeviceStatus? _last;

    public void Update(DeviceStatus status)
    {
        Note(status);
        NetworkName = string.IsNullOrEmpty(status.Network) ? "Wi-Fi" : status.Network;
        NetworkDetail = status.Wifi == WifiLevel.Disconnected ? "Not connected" : $"Connected · {status.Wifi}";
        BatteryDetail = status.Battery is null ? "No battery" : status.IsCharging ? "Charging" : "Not charging";
        Wifi = status.Wifi;
        BatteryPercent = Math.Clamp(status.Battery ?? 0, 0, 100);
        BatteryText = status.Battery is null ? "" : $"{BatteryPercent}%";
        Battery = status switch
        {
            { Battery: null } => BatteryLevel.None,
            { IsCharging: true } => BatteryLevel.Charging,
            { Battery: < VeryLowBelow } => BatteryLevel.VeryLow,
            { Battery: < LowBelow } => BatteryLevel.Low,
            _ => BatteryLevel.Normal,
        };
        (WarningTitle, WarningDetail) = Battery switch
        {
            BatteryLevel.Low => ($"Low battery ({BatteryText})", "Plug in soon"),
            BatteryLevel.VeryLow => ($"Battery very low ({BatteryText})", "Plug in now"),
            _ => ("", ""),
        };
        HasWarning = Battery is BatteryLevel.Low or BatteryLevel.VeryLow;
    }

    private void Note(DeviceStatus now)
    {
        var was = _last;
        _last = now;
        if (was is null)
        {
            Log.Info("Device", now.Battery is null ? "No battery found" : $"Battery at {now.Battery}%");
            return;
        }
        var offline = now.Wifi == WifiLevel.Disconnected;
        if (offline != (was.Wifi == WifiLevel.Disconnected)) Log.Info("Device", offline ? "Wi-Fi disconnected" : "Wi-Fi connected");
        if (now.IsCharging != was.IsCharging) Log.Info("Device", $"{(now.IsCharging ? "Plugged in" : "Unplugged")} at {now.Battery}%");
    }
}
