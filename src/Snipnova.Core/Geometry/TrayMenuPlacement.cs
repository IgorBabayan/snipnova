namespace Snipnova.Core.Geometry;

/// <summary>
/// What the menu of the tray icon is placed against, in physical pixels: the icon itself (or the pointer, as a
/// one pixel rectangle, when the shell cannot say where the icon is) and the part of its monitor that the
/// taskbar leaves free.
/// </summary>
public readonly record struct TrayMenuAnchor(ScreenRect Icon, ScreenRect WorkArea);

public static class TrayMenuPlacement
{
    /// <summary>
    /// The top left corner for a menu of the given size: directly above the icon and centred on it, then moved
    /// only as far as it takes to lie wholly inside the work area. An icon in the taskbar therefore gets its
    /// menu resting on the taskbar's edge, and one in the overflow flyout gets it on its own top edge. The menu
    /// goes below the icon only when there is no room above it, which is the case for a taskbar docked to the
    /// top of the screen.
    /// </summary>
    public static ScreenPoint Place(TrayMenuAnchor anchor, int menuWidth, int menuHeight)
    {
        var (icon, work) = anchor;
        var x = icon.X + (icon.Width - menuWidth) / 2;
        var y = icon.Y - menuHeight;
        if (work.IsEmpty) return new ScreenPoint(x, y);

        if (y < work.Y && icon.Bottom + menuHeight <= work.Bottom) y = icon.Bottom;
        var placed = new ScreenRect(x, y, menuWidth, menuHeight).MoveInside(work);
        return new ScreenPoint(placed.X, placed.Y);
    }
}
