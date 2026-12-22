using Avalonia;
using Avalonia.Controls;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Geometry;

namespace Snipnova.Desktop.Services;

/// <summary>
/// Keeps the menu of the tray icon above the icon. Where the toolkit draws that menu itself it is a window of
/// its own, opened at the pointer and growing downwards, so most of it ends up under the taskbar or off the
/// screen. The window is moved as soon as it opens, before its first frame, and again whenever the toolkit
/// lays it out and puts it back.
/// </summary>
internal static class TrayMenuPositioner
{
    /// <summary>The toolkit names the menu's window with this prefix followed by the icon's tooltip.</summary>
    private const string MenuWindowPrefix = "AvaloniaTrayPopupRoot_";

    public static IDisposable Attach(ITrayMenuPlacementService placement) =>
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) =>
        {
            if (window.Name?.StartsWith(MenuWindowPrefix, StringComparison.Ordinal) != true) return;
            // The icon does not move while its menu is open: it is located once, and placing is arithmetic.
            if (placement.Locate() is not { } anchor) return;

            void Place()
            {
                if (window.TryGetPlatformHandle()?.Handle is not { } handle || placement.GetWindowBounds(handle) is not { } bounds) return;
                var target = TrayMenuPlacement.Place(anchor, bounds.Width, bounds.Height);
                if (target.X != bounds.X || target.Y != bounds.Y) window.Position = new PixelPoint(target.X, target.Y);
            }

            Place();
            // A layout pass can resize the menu and makes the toolkit position it again.
            window.PositionChanged += (_, _) => Place();
            window.LayoutUpdated += (_, _) => Place();
        });
}
