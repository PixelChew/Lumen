using System.Diagnostics;
using Lumen.Core;
using Lumen.Presentation;
using Microsoft.Win32;

namespace Lumen.App.Platform;

internal sealed class SystemControls(Action exit, Action restart) : ISystemControls
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Lumen";

    public void ChangeNetwork()
    {
        Log.Info("System", "Opened the network list");
        Open("ms-availablenetworks:");
    }
    public void RestartLumen()
    {
        Log.Info("System", "Restart Lumen tapped");
        restart();
    }
    public void Restart()
    {
        Log.Info("System", "Restart device tapped");
        ShutDownWith("/r");
    }
    public void ShutDown()
    {
        Log.Info("System", "Shut down tapped");
        ShutDownWith("/s");
    }
    public void Exit()
    {
        Log.Info("System", "Exit tapped");
        exit();
    }

    public bool StartsWithWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Name) is string path && path.Trim('"').Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) key.SetValue(Name, $"\"{Environment.ProcessPath}\"");
                else key.DeleteValue(Name, throwOnMissingValue: false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { /* The switch reads back what is really set. */ }
        }
    }

    private static void ShutDownWith(string what) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), $"{what} /t 0") { CreateNoWindow = true, UseShellExecute = false })?.Dispose();

    private static void Open(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { /* Windows has no such page. */ }
    }
}
