using System.Runtime.InteropServices;

namespace Lumen.App.Platform;

/// <summary>How long since anyone touched the screen, moved the mouse or pressed a key.</summary>
internal static partial class Idle
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { public uint Size; public uint Time; }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInput info);

    public static TimeSpan Time()
    {
        var info = new LastInput { Size = 8 };
        return GetLastInputInfo(ref info) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.Time)) : TimeSpan.Zero;
    }
}
