using System.Runtime.InteropServices;
using Snipnova.Application.Abstractions;
using Snipnova.Application.Windows;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Platform.Windows.Interop;
using static Snipnova.Platform.Windows.Interop.NativeMethods;

namespace Snipnova.Platform.Windows;

public sealed unsafe class WindowsWindowService : IWindowEnumerationService, IWindowCaptureService
{
    private static readonly uint OwnProcessId = (uint)Environment.ProcessId;

    public IReadOnlyList<WindowInfo> GetVisibleWindows()
    {
        var list = new List<WindowInfo>(32);
        var handle = GCHandle.Alloc(list);
        try
        {
            // EnumWindows walks the z-order from top to bottom, which is the order callers rely on.
            EnumWindows(&OnWindow, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return list;
    }

    public WindowInfo? GetForegroundWindow()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        return hwnd == 0 ? null : Describe(hwnd, requireAppWindow: false);
    }

    public void Activate(nint handle) => ForegroundActivator.Activate(handle, new ForegroundApi());

    /// <summary>A struct, so activating a window allocates nothing.</summary>
    private struct ForegroundApi : IForegroundWindowApi
    {
        private uint _attachedTo;

        public readonly bool TrySetForeground(nint window)
        {
            if (!SetForegroundWindow(window)) return false;
            BringWindowToTop(window);
            return true;
        }

        public readonly void SendNeutralInput()
        {
            // A mouse event that neither moves nor clicks: INPUT_MOUSE (0) with no flags set.
            INPUT input = default;
            SendInput(1, &input, sizeof(INPUT));
        }

        public bool AttachToForegroundThread(bool attach)
        {
            var self = GetCurrentThreadId();
            if (!attach)
            {
                var attached = _attachedTo;
                _attachedTo = 0;
                return attached != 0 && AttachThreadInput(self, attached, false);
            }

            var foreground = NativeMethods.GetForegroundWindow();
            var owner = foreground == 0 ? 0 : GetWindowThreadProcessId(foreground, out _);
            if (owner == 0 || owner == self || !AttachThreadInput(self, owner, true)) return false;
            _attachedTo = owner;
            return true;
        }
    }

    public ScreenPoint? GetCursorPosition() => GetCursorPos(out var p) ? new ScreenPoint(p.X, p.Y) : null;

    public PixelBuffer? GetWindowIcon(nint handle)
    {
        const int size = 32;
        nint icon = 0;
        if (SendMessageTimeout(handle, WM_GETICON, 1, 0, SMTO_ABORTIFHUNG, 50, out var big) != 0) icon = big;
        if (icon == 0) icon = GetClassLongPtr(handle, GCLP_HICON);
        if (icon == 0) return null;

        using var dib = new DibSection(size, size);
        new Span<byte>((void*)dib.Bits, size * size * 4).Clear();
        if (!DrawIconEx(dib.Dc, 0, 0, icon, size, size, 0, 0, DI_NORMAL)) return null;

        var buffer = dib.ToPixelBuffer(isOpaque: false);
        // Icons without an alpha channel come out with alpha 0 everywhere; make their drawn pixels opaque.
        var pixels = new Span<uint>((void*)buffer.Pointer, size * size);
        var hasAlpha = false;
        foreach (var p in pixels)
            if (p >> 24 != 0) { hasAlpha = true; break; }
        if (!hasAlpha)
            for (var i = 0; i < pixels.Length; i++)
                if (pixels[i] != 0) pixels[i] |= 0xFF000000;
        return buffer;
    }

    public Task<PixelBuffer?> CaptureWindowAsync(WindowInfo window, CancellationToken cancellationToken) =>
        Task.Run(() => CaptureWindow(window), cancellationToken);

    private static PixelBuffer? CaptureWindow(WindowInfo window)
    {
        if (!GetWindowRect(window.Handle, out var outer)) return null;
        int width = outer.Right - outer.Left, height = outer.Bottom - outer.Top;
        if (width <= 0 || height <= 0) return null;

        using var dib = new DibSection(width, height);
        if (!PrintWindow(window.Handle, dib.Dc, PW_RENDERFULLCONTENT)) return null;

        // PrintWindow renders the full window rectangle including the invisible resize border; trim to the visible frame.
        using var full = dib.ToPixelBuffer(isOpaque: true);
        var visible = window.Bounds.Offset(-outer.Left, -outer.Top).Intersect(new ScreenRect(0, 0, width, height));
        return visible.IsEmpty ? null : full.Crop(visible);
    }

    [UnmanagedCallersOnly]
    private static int OnWindow(nint hwnd, nint lParam)
    {
        var list = (List<WindowInfo>)GCHandle.FromIntPtr(lParam).Target!;
        if (Describe(hwnd, requireAppWindow: true) is { } info) list.Add(info);
        return 1;
    }

    private static WindowInfo? Describe(nint hwnd, bool requireAppWindow)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd)) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == OwnProcessId) return null;

        int cloaked = 0;
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, &cloaked, sizeof(int)) == 0 && cloaked != 0) return null;

        var className = stackalloc char[64];
        var classLength = GetClassName(hwnd, className, 64);
        var cls = new ReadOnlySpan<char>(className, Math.Max(0, classLength));
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return null;

        if (requireAppWindow)
        {
            var ex = (long)GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return null;
        }

        RECT rect;
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, &rect, (uint)sizeof(RECT)) != 0 && !GetWindowRect(hwnd, out rect))
            return null;
        var bounds = new ScreenRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        if (bounds.IsEmpty) return null;

        var text = stackalloc char[256];
        var length = GetWindowText(hwnd, text, 256);
        var title = length > 0 ? new string(text, 0, length) : "";
        if (requireAppWindow && title.Length == 0) return null;

        return new WindowInfo(hwnd, title, GetProcessName(pid), bounds, (int)pid);
    }

    private static string GetProcessName(uint pid)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == 0) return "";
        try
        {
            var buffer = stackalloc char[1024];
            uint size = 1024;
            return QueryFullProcessImageName(process, 0, buffer, ref size)
                ? Path.GetFileNameWithoutExtension(new string(buffer, 0, (int)size))
                : "";
        }
        finally
        {
            CloseHandle(process);
        }
    }
}
