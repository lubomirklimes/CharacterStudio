using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CharacterStudio.App.Tests;

/// <summary>Window sizes in UI tests, independent of the display the tests run on.</summary>
/// <remarks>Windows limits every window to the size of the desktop plus its frame (the maximum tracking size of WM_GETMINMAXINFO): on a
/// 1024 × 768 desktop at 100 % scaling, such as a GitHub-hosted runner, a window requested at 1280 × 850 DIPs becomes 1044 × 788, and its
/// Width and Height report the reduced size. A test that lays out a window at a given size lifts that limit for its window, so the window
/// gets exactly the requested size on any display. The application never does this: it fits its windows to the working area
/// (<see cref="WindowPlacement"/>).</remarks>
static class TestDesktop
{
    /// <summary>Shows <paramref name="window"/> at the Width and Height it requests (its own values or the test's), also when they exceed
    /// the desktop; later size changes are not limited by the desktop either.</summary>
    public static void Show(Window window)
    {
        double width = window.Width, height = window.Height;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        HwndSource.FromHwnd(handle)!.AddHook(RaiseMaximumTrackingSize);
        window.Show();
        // Creating the window already applied the desktop's limit (and wrote it back to Width and Height): request the size again.
        if (!double.IsNaN(width)) window.Width = width;
        if (!double.IsNaN(height)) window.Height = height;
    }

    static IntPtr RaiseMaximumTrackingSize(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int GetMinMaxInfo = 0x0024, Unlimited = 32000;
        if (message == GetMinMaxInfo)
        {
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.MaxTrackSize = new Point32 { X = Unlimited, Y = Unlimited };
            Marshal.StructureToPtr(info, lParam, false);
        }
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)] struct Point32 { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct MinMaxInfo { public Point32 Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
}
