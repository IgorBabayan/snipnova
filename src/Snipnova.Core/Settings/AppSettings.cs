using Snipnova.Core.Capture;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Storage;

namespace Snipnova.Core.Settings;

public enum ThemePreference
{
    System,
    Dark,
    Light,
}

public enum ToolbarPosition
{
    Top,
    Bottom,
}

public sealed class GeneralSettings
{
    public bool LaunchOnStartup { get; set; }
    public bool StartMinimized { get; set; } = true;
    public bool ShowTrayIcon { get; set; } = true;
    public bool ShowNotifications { get; set; } = true;
    public bool RememberLastMode { get; set; }
    public CaptureMode DefaultMode { get; set; } = CaptureMode.Rectangle;
    public CaptureMode LastMode { get; set; } = CaptureMode.Rectangle;
}

public sealed class ShortcutSettings
{
    public string OpenToolbar { get; set; } = "PrintScreen";
    public string Rectangle { get; set; } = "Shift+PrintScreen";
    public string ActiveWindow { get; set; } = "Alt+PrintScreen";
    public string Application { get; set; } = "Ctrl+PrintScreen";
    public string Fullscreen { get; set; } = "Ctrl+Shift+PrintScreen";
}

public sealed class OutputSettings
{
    public bool CopyToClipboard { get; set; } = true;
    public bool SaveToFile { get; set; }
    /// <summary>Null or empty means "Pictures/Screenshot" inside the user's pictures folder.</summary>
    public string? Directory { get; set; }
    public ImageFormat Format { get; set; } = ImageFormat.Png;
    public int Quality { get; set; } = 90;
    public string FilenamePattern { get; set; } = Storage.FilenamePattern.Default;
    public bool AskWhereToSave { get; set; }
}

public sealed class CaptureSettings
{
    public static readonly int[] AllowedDelays = [0, 3, 5, 10];

    public bool IncludeCursor { get; set; }
    public bool ShowDimensions { get; set; } = true;
    public bool ShowCrosshair { get; set; } = true;
    public double OverlayOpacity { get; set; } = 0.45;
    public bool EnableMagnifier { get; set; } = true;
    public int DelaySeconds { get; set; }
}

public sealed class AppearanceSettings
{
    public const string DefaultAccent = "#7C5CFF";

    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public string AccentColor { get; set; } = DefaultAccent;
    public bool EnableAnimations { get; set; } = true;
    public ToolbarPosition ToolbarPosition { get; set; } = ToolbarPosition.Top;
}

public sealed class AppSettings
{
    /// <summary>Version 2 gave the four capture modes their own default shortcuts.</summary>
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralSettings General { get; set; } = new();
    public ShortcutSettings Shortcuts { get; set; } = new();
    public OutputSettings Output { get; set; } = new();
    public CaptureSettings Capture { get; set; } = new();
    public AppearanceSettings Appearance { get; set; } = new();

    /// <summary>Repairs values that are missing or out of range, for example after a hand edited settings file.</summary>
    public AppSettings Normalize()
    {
        General ??= new();
        Shortcuts ??= new();
        Output ??= new();
        Capture ??= new();
        Appearance ??= new();

        if (!Enum.IsDefined(General.DefaultMode)) General.DefaultMode = CaptureMode.Rectangle;
        if (!Enum.IsDefined(General.LastMode)) General.LastMode = General.DefaultMode;

        Shortcuts.OpenToolbar ??= "";
        Shortcuts.Rectangle ??= "";
        Shortcuts.ActiveWindow ??= "";
        Shortcuts.Application ??= "";
        Shortcuts.Fullscreen ??= "";
        if (SchemaVersion < 2) AdoptDefaultModeShortcuts();
        if (SchemaVersion < CurrentSchemaVersion) SchemaVersion = CurrentSchemaVersion;

        if (!Enum.IsDefined(Output.Format)) Output.Format = ImageFormat.Png;
        Output.Quality = Math.Clamp(Output.Quality, 1, 100);
        if (string.IsNullOrWhiteSpace(Output.FilenamePattern)) Output.FilenamePattern = FilenamePattern.Default;
        if (string.IsNullOrWhiteSpace(Output.Directory)) Output.Directory = null;
        // A capture must always go somewhere.
        if (!Output.CopyToClipboard && !Output.SaveToFile) Output.CopyToClipboard = true;

        Capture.OverlayOpacity = double.IsFinite(Capture.OverlayOpacity) ? Math.Clamp(Capture.OverlayOpacity, 0.1, 0.9) : 0.45;
        if (Array.IndexOf(CaptureSettings.AllowedDelays, Capture.DelaySeconds) < 0) Capture.DelaySeconds = 0;

        if (!Enum.IsDefined(Appearance.Theme)) Appearance.Theme = ThemePreference.System;
        if (!Enum.IsDefined(Appearance.ToolbarPosition)) Appearance.ToolbarPosition = ToolbarPosition.Top;
        if (!IsHexColor(Appearance.AccentColor)) Appearance.AccentColor = AppearanceSettings.DefaultAccent;
        return this;
    }

    public CaptureMode InitialMode => General.RememberLastMode ? General.LastMode : General.DefaultMode;

    /// <summary>
    /// Settings written before the capture modes had default shortcuts stored them as empty. Those take the
    /// new defaults once; a shortcut the user assigned is kept, and a default that is already in use is skipped.
    /// </summary>
    private void AdoptDefaultModeShortcuts()
    {
        var defaults = new ShortcutSettings();
        Shortcuts.Rectangle = AdoptDefault(Shortcuts.Rectangle, defaults.Rectangle);
        Shortcuts.ActiveWindow = AdoptDefault(Shortcuts.ActiveWindow, defaults.ActiveWindow);
        Shortcuts.Application = AdoptDefault(Shortcuts.Application, defaults.Application);
        Shortcuts.Fullscreen = AdoptDefault(Shortcuts.Fullscreen, defaults.Fullscreen);
    }

    private string AdoptDefault(string current, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(current)) return current;
        var wanted = HotkeyGesture.Parse(fallback);
        return IsUsed(Shortcuts.OpenToolbar, wanted) || IsUsed(Shortcuts.Rectangle, wanted) || IsUsed(Shortcuts.ActiveWindow, wanted)
            || IsUsed(Shortcuts.Application, wanted) || IsUsed(Shortcuts.Fullscreen, wanted)
            ? current
            : fallback;
    }

    private static bool IsUsed(string configured, HotkeyGesture wanted) =>
        HotkeyGesture.TryParse(configured, out var gesture) && gesture == wanted;

    private static bool IsHexColor(string? value)
    {
        if (value is null || value.Length != 7 || value[0] != '#') return false;
        for (var i = 1; i < value.Length; i++)
            if (!char.IsAsciiHexDigit(value[i])) return false;
        return true;
    }
}
