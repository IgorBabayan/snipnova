using System.Runtime.InteropServices;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Platform.Windows.Interop;
using static Snipnova.Platform.Windows.Interop.NativeMethods;

namespace Snipnova.Platform.Windows;

/// <summary>
/// Asks Windows for the monitors every time. The answer is in the same physical pixels the screen is copied in,
/// it costs a few microseconds and it can be read on any thread. A cached list is not good enough here: a game
/// that changes the display mode can leave such a cache describing monitors that no longer exist, and then
/// nothing can be captured until the display changes again.
/// </summary>
public sealed unsafe class WindowsMonitorService : IMonitorService
{
    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var list = new List<MonitorInfo>(4);
        var handle = GCHandle.Alloc(list);
        try
        {
            EnumDisplayMonitors(0, null, &OnMonitor, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        // The whole desktop is the last resort: BitBlt can copy it even when no monitor could be described.
        var desktop = new ScreenRect(
            GetSystemMetrics(SM_XVIRTUALSCREEN), GetSystemMetrics(SM_YVIRTUALSCREEN),
            GetSystemMetrics(SM_CXVIRTUALSCREEN), GetSystemMetrics(SM_CYVIRTUALSCREEN));
        return MonitorLayout.Normalize(list, desktop, DpiMath.ScaleFromDpi(GetDpiForSystem()));
    }

    [UnmanagedCallersOnly]
    private static int OnMonitor(nint monitor, nint hdc, RECT* rect, nint lParam)
    {
        var list = (List<MonitorInfo>)GCHandle.FromIntPtr(lParam).Target!;

        // The rectangle passed in is the monitor's own; it is kept when the monitor cannot be asked for more.
        var bounds = rect is null ? default : *rect;
        var primary = false;
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (GetMonitorInfo(monitor, &info))
        {
            bounds = info.rcMonitor;
            primary = (info.dwFlags & MONITORINFOF_PRIMARY) != 0;
        }

        var scaling = GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out var dpi, out _) == 0 ? DpiMath.ScaleFromDpi(dpi) : 1.0;
        var index = list.Count;
        list.Add(new MonitorInfo(index, $"Display {index + 1}",
            new ScreenRect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top), scaling, primary));
        return 1;
    }
}
