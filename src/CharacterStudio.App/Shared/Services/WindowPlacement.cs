using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CharacterStudio.App;

/// <summary>Places a window on the monitor the user is working on (the one under the mouse pointer), within its working area (the
/// screen without the taskbar), in that monitor's own pixels, so it is centered correctly at any display scaling.</summary>
public static class WindowPlacement
{
    /// <summary>Centers <paramref name="window"/> in the working area of the monitor under the pointer, shrinking it when it does not fit.
    /// Call it once the window has a handle (SourceInitialized) and before it is shown.</summary>
    public static void CenterOnActiveMonitor(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero || !GetCursorPos(out var cursor)) return;
        var monitor = MonitorFromPoint(cursor, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;
        var area = info.Work;
        // the window's DPI in the process's own DPI awareness (the coordinates above are in the same terms)
        double scale = Math.Max(96, GetDpiForWindow(handle)) / 96.0;
        int areaWidth = area.Right - area.Left, areaHeight = area.Bottom - area.Top;
        int width = Math.Min(areaWidth, (int)Math.Round(window.Width * scale)), height = Math.Min(areaHeight, (int)Math.Round(window.Height * scale));
        int x = area.Left + (areaWidth - width) / 2, y = area.Top + (areaHeight - height) / 2;
        SetWindowPos(handle, IntPtr.Zero, x, y, width, height, NoZOrder | NoActivate);
    }

    const uint MonitorDefaultToNearest = 2, NoZOrder = 0x0004, NoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)] struct Point32 { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect32 Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point32 point);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point32 point, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
