using Snipnova.Core.Capture;
using Snipnova.Core.Imaging;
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
    public string Rectangle { get; set; } = "";
    public string ActiveWindow { get; set; } = "";
    public string Application { get; set; } = "";
    public string Fullscreen { get; set; } = "";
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
    public int SchemaVersion { get; set; } = 1;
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

    private static bool IsHexColor(string? value)
    {
        if (value is null || value.Length != 7 || value[0] != '#') return false;
        for (var i = 1; i < value.Length; i++)
            if (!char.IsAsciiHexDigit(value[i])) return false;
        return true;
    }
}
