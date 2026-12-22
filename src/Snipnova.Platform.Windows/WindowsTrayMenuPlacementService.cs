using System.Runtime.InteropServices;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Geometry;
using Snipnova.Platform.Windows.Interop;
using static Snipnova.Platform.Windows.Interop.NativeMethods;

namespace Snipnova.Platform.Windows;

/// <summary>
/// Asks the shell where the tray icon is. The windowing toolkit opens the icon's menu at the pointer and lets
/// it grow downwards, which puts most of it under the taskbar or off the screen; with the icon's rectangle
/// the menu can be put above the icon instead.
/// </summary>
public sealed unsafe class WindowsTrayMenuPlacementService : ITrayMenuPlacementService
{
    /// <summary>The toolkit registers its tray icons on a hidden window of this class and numbers them from one.</summary>
    private const string OwnerClassPrefix = "AvaloniaMessageWindow";
    private const uint LastIconId = 4;

    private nint _owner;
    private uint _iconId = 1;

    public TrayMenuAnchor? Locate()
    {
        if (!TryGetIconRect(out var icon))
        {
            // The pointer is on the icon whenever the menu was opened with the mouse.
            if (!GetCursorPos(out var pointer)) return null;
            icon = new RECT { Left = pointer.X, Top = pointer.Y, Right = pointer.X + 1, Bottom = pointer.Y + 1 };
        }

        var work = default(ScreenRect);
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (GetMonitorInfo(MonitorFromRect(&icon, MONITOR_DEFAULTTONEAREST), &info)) work = ToScreenRect(info.rcWork);
        return new TrayMenuAnchor(ToScreenRect(icon), work);
    }

    public ScreenRect? GetWindowBounds(nint window) =>
        window != 0 && GetWindowRect(window, out var rect) ? ToScreenRect(rect) : null;

    private bool TryGetIconRect(out RECT rect)
    {
        rect = default;
        if (_owner == 0)
        {
            // The owner is a window of the UI thread, which is the thread the menu is opened on.
            nint found = 0;
            EnumThreadWindows(GetCurrentThreadId(), &OnThreadWindow, (nint)(&found));
            if ((_owner = found) == 0) return false;
        }

        // The id that answered last time is asked first, so this is one call to the shell per menu.
        for (uint attempt = 0; attempt < LastIconId; attempt++)
        {
            var id = (_iconId - 1 + attempt) % LastIconId + 1;
            var identifier = new NOTIFYICONIDENTIFIER { cbSize = (uint)sizeof(NOTIFYICONIDENTIFIER), hWnd = _owner, uID = id };
            RECT location;
            if (Shell_NotifyIconGetRect(&identifier, &location) != 0 || location.Right <= location.Left || location.Bottom <= location.Top) continue;
            _iconId = id;
            rect = location;
            return true;
        }

        return false;
    }

    [UnmanagedCallersOnly]
    private static int OnThreadWindow(nint hwnd, nint lParam)
    {
        var name = stackalloc char[64];
        var length = GetClassName(hwnd, name, 64);
        if (length <= 0 || !new ReadOnlySpan<char>(name, length).StartsWith(OwnerClassPrefix, StringComparison.Ordinal)) return 1;
        *(nint*)lParam = hwnd;
        return 0;
    }

    private static ScreenRect ToScreenRect(RECT rect) => new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
}
