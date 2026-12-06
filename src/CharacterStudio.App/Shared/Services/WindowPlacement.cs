using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CharacterStudio.App;

/// <summary>Places a window on the monitor the user is working on (the one under the mouse pointer), within its working area (the
/// screen without the taskbar), in that monitor's own pixels, so it is centered correctly at any display scaling.</summary>
public static class WindowPlacement
{
    /// <summary>Centers <paramref name="window"/> in the working area of the monitor under the pointer, shrinking it when it does not fit.
    /// Without a pointer position (no input desktop, for example a locked session) the monitor nearest to the window is used.
    /// Call it once the window has a handle (SourceInitialized) and before it is shown.</summary>
    public static void CenterOnActiveMonitor(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var monitor = GetCursorPos(out var cursor) ? MonitorFromPoint(cursor, MonitorDefaultToNearest) : MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return;
        // the window's DPI in the process's own DPI awareness (the coordinates above are in the same terms)
        double scale = Math.Max(96, GetDpiForWindow(handle)) / 96.0;
        var area = new Int32Rect(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top);
        var bounds = Centered(area, window.Width, window.Height, scale);
        SetWindowPos(handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, NoZOrder | NoActivate);
    }

    /// <summary>The bounds (pixels) of a window of <paramref name="width"/> × <paramref name="height"/> DIPs at <paramref name="scale"/>
    /// (DPI / 96), centered in the working area <paramref name="area"/> (pixels) and reduced to it in each direction where it is larger.</summary>
    public static Int32Rect Centered(Int32Rect area, double width, double height, double scale)
    {
        int w = Math.Min(area.Width, (int)Math.Round(width * scale)), h = Math.Min(area.Height, (int)Math.Round(height * scale));
        return new Int32Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    const uint MonitorDefaultToNearest = 2, NoZOrder = 0x0004, NoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)] struct Point32 { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Rect32 { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect32 Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point32 point);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point32 point, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
