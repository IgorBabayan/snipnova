namespace Snipnova.Application.Startup;

/// <summary>Decides what the user sees when Snipnova starts.</summary>
public static class StartupPolicy
{
    /// <summary>
    /// Whether the settings window should open on startup.
    /// A background application that shows nothing at all cannot be found again: there may be no system tray
    /// (GNOME and most Wayland compositors have none by default) and the capture shortcut may be taken by the
    /// desktop. So the very first run always opens the window; "start minimized" only applies once the user
    /// has settings of their own, which means they have seen the window at least once.
    /// </summary>
    public static bool ShouldShowSettings(bool isFirstLaunch, bool hasExistingSettings, bool startMinimized) =>
        !isFirstLaunch || !hasExistingSettings || !startMinimized;
}
