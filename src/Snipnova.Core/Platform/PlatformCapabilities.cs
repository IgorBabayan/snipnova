using Snipnova.Core.Capture;

namespace Snipnova.Core.Platform;

public enum LinuxSessionType
{
    Unknown,
    X11,
    Wayland,
}

public enum LinuxDesktop
{
    Other,
    Gnome,
    Kde,
    Hyprland,
}

public sealed record LinuxSession(LinuxSessionType Type, LinuxDesktop Desktop)
{
    /// <summary>Detects the session from environment variables. <paramref name="env"/> returns null for unset variables.</summary>
    public static LinuxSession Detect(Func<string, string?> env)
    {
        var sessionType = env("XDG_SESSION_TYPE")?.Trim().ToLowerInvariant();
        var hasWayland = !string.IsNullOrEmpty(env("WAYLAND_DISPLAY"));
        var hasX = !string.IsNullOrEmpty(env("DISPLAY"));

        var type = sessionType switch
        {
            "wayland" => LinuxSessionType.Wayland,
            "x11" => LinuxSessionType.X11,
            _ => hasWayland ? LinuxSessionType.Wayland : hasX ? LinuxSessionType.X11 : LinuxSessionType.Unknown,
        };

        var desktopNames = $"{env("XDG_CURRENT_DESKTOP")}:{env("XDG_SESSION_DESKTOP")}".ToLowerInvariant();
        var desktop =
            !string.IsNullOrEmpty(env("HYPRLAND_INSTANCE_SIGNATURE")) || desktopNames.Contains("hyprland") ? LinuxDesktop.Hyprland
            : desktopNames.Contains("kde") || desktopNames.Contains("plasma") ? LinuxDesktop.Kde
            : desktopNames.Contains("gnome") || desktopNames.Contains("unity") ? LinuxDesktop.Gnome
            : LinuxDesktop.Other;

        return new LinuxSession(type, desktop);
    }
}

/// <summary>Describes what the current platform session can actually do. Nothing outside this description is attempted.</summary>
public sealed record PlatformCapabilities
{
    public required string Platform { get; init; }
    public bool ScreenCapture { get; init; }
    public bool WindowEnumeration { get; init; }
    public bool ActiveWindowDetection { get; init; }
    public bool OccludedWindowCapture { get; init; }
    public bool GlobalHotkeys { get; init; }
    public bool CursorCapture { get; init; }
    public bool AutoStart { get; init; }
    /// <summary>Capturing asks the desktop for permission and may show a system dialog.</summary>
    public bool CaptureNeedsUserConsent { get; init; }
    /// <summary>How to trigger captures when global shortcuts cannot be registered or collide with the system.</summary>
    public string HotkeyGuidance { get; init; } = "";
    public string CaptureGuidance { get; init; } = "";

    public bool Supports(CaptureMode mode) => UnavailableReason(mode) is null;

    public string? UnavailableReason(CaptureMode mode)
    {
        if (!ScreenCapture) return $"Screen capture is not available on {Platform}. {CaptureGuidance}".TrimEnd();
        return mode switch
        {
            CaptureMode.ActiveWindow when !ActiveWindowDetection =>
                $"{Platform} does not let applications find the active window. Use rectangle capture instead.",
            CaptureMode.Application when !WindowEnumeration =>
                $"{Platform} does not let applications list other windows. Use rectangle capture instead.",
            _ => null,
        };
    }

    public static PlatformCapabilities ForWindows() => new()
    {
        Platform = "Windows",
        ScreenCapture = true,
        WindowEnumeration = true,
        ActiveWindowDetection = true,
        OccludedWindowCapture = true,
        GlobalHotkeys = true,
        CursorCapture = true,
        AutoStart = true,
        HotkeyGuidance =
            "If Print Screen is taken by Snipping Tool, open Windows Settings > Accessibility > Keyboard and turn off " +
            "\"Use the Print screen key to open screen capture\", then restart Snipnova. Other apps that grab the same " +
            "shortcut (OneDrive, Lightshot, ShareX) must release it in their own settings.",
    };

    public static PlatformCapabilities ForLinux(LinuxSession session, bool compositingManager = false) => session.Type switch
    {
        LinuxSessionType.X11 => new()
        {
            Platform = "Linux (X11)",
            ScreenCapture = true,
            WindowEnumeration = true,
            ActiveWindowDetection = true,
            OccludedWindowCapture = compositingManager,
            GlobalHotkeys = true,
            CursorCapture = true,
            AutoStart = true,
            HotkeyGuidance =
                "If the shortcut is already grabbed, remove it from your desktop's keyboard settings " +
                "(GNOME: Settings > Keyboard > Shortcuts > Screenshots; KDE: System Settings > Shortcuts > Spectacle) " +
                "or bind a custom shortcut to the command: snipnova --capture rectangle",
        },
        LinuxSessionType.Wayland => new()
        {
            Platform = session.Desktop switch
            {
                LinuxDesktop.Gnome => "Linux (Wayland, GNOME)",
                LinuxDesktop.Kde => "Linux (Wayland, KDE Plasma)",
                LinuxDesktop.Hyprland => "Linux (Wayland, Hyprland)",
                _ => "Linux (Wayland)",
            },
            ScreenCapture = true,
            CaptureNeedsUserConsent = true,
            AutoStart = true,
            CaptureGuidance = "Screenshots are taken through the XDG Desktop Portal; xdg-desktop-portal and a backend for your desktop must be running.",
            HotkeyGuidance = session.Desktop switch
            {
                LinuxDesktop.Hyprland =>
                    "Wayland does not allow applications to grab keys. Add to hyprland.conf: bind = , Print, exec, snipnova --capture rectangle",
                LinuxDesktop.Kde =>
                    "Wayland does not allow applications to grab keys. In System Settings > Shortcuts add a command shortcut for: snipnova --capture rectangle",
                LinuxDesktop.Gnome =>
                    "Wayland does not allow applications to grab keys. In Settings > Keyboard > View and Customize Shortcuts > Custom Shortcuts add: snipnova --capture rectangle",
                _ =>
                    "Wayland does not allow applications to grab keys. Bind a compositor shortcut to the command: snipnova --capture rectangle",
            },
        },
        _ => new()
        {
            Platform = "Linux (no graphical session)",
            CaptureGuidance = "Neither an X11 nor a Wayland session was detected.",
        },
    };
}

/// <summary>Builds the XDG autostart entry (~/.config/autostart/snipnova.desktop).</summary>
public static class LinuxDesktopEntry
{
    public const string FileName = "snipnova.desktop";

    public static string Build(string executablePath)
    {
        // Exec values are quoted when they contain reserved characters; quotes, backslashes, backticks and
        // dollar signs inside the quotes must be escaped (Desktop Entry Specification, "The Exec key").
        var needsQuoting = executablePath.AsSpan().IndexOfAny(" \t\n\"'\\><~|&;$*?#()`") >= 0;
        var exec = executablePath;
        if (needsQuoting)
        {
            exec = "\"" + executablePath.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("`", "\\`").Replace("$", "\\$") + "\"";
        }

        return string.Join('\n',
            "[Desktop Entry]",
            "Type=Application",
            "Name=Snipnova",
            "Comment=Screen capture tool",
            $"Exec={exec} --background",
            "Icon=snipnova",
            "Terminal=false",
            "Categories=Utility;Graphics;",
            "StartupNotify=false",
            "X-GNOME-Autostart-enabled=true",
            "");
    }
}
