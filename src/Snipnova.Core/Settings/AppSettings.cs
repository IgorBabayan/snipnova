using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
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

    /// <summary>
    /// In-application shortcuts the user changed, keyed by <see cref="ShortcutDefinition.Id"/>. An empty value
    /// means the shortcut was removed; an action that is not listed uses its default.
    /// </summary>
    public Dictionary<string, string> Custom { get; set; } = [];
}

public sealed class OutputSettings
{
    public bool CopyToClipboard { get; set; } = true;
    public bool SaveToFile { get; set; }
    /// <summary>Null or empty means the default: the system's Screenshots folder on Windows, "Screenshot" inside the user's pictures folder elsewhere.</summary>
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

public enum EditorToolbarPlacement
{
    /// <summary>Next to the capture region, outside of it whenever there is room.</summary>
    NearSelection,
    Top,
    Bottom,
}

public enum ToolbarIconSize
{
    Small,
    Medium,
    Large,
}

public enum ToolbarAppearance
{
    Translucent,
    Solid,
}

/// <summary>The properties one drawing tool was last used with, in a form that is easy to read in the settings file.</summary>
public sealed class StoredToolProperties
{
    public string Color { get; set; } = EditorSettings.DefaultColor;
    public string? SecondaryColor { get; set; }
    public double Thickness { get; set; } = 3;
    public double Opacity { get; set; } = 1;
    public string FontFamily { get; set; } = TextAnnotation.DefaultFontFamily;
    public double FontSize { get; set; } = 18;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public TextAlignmentMode Alignment { get; set; }
    public double CornerRadius { get; set; }
    public ArrowheadStyle Arrowhead { get; set; }
    public double BlurIntensity { get; set; } = 12;
    public double PixelSize { get; set; } = 12;
    public double StepSize { get; set; } = 28;
    public StepShape StepShape { get; set; }
}

public sealed class EditorSettings
{
    public const string DefaultColor = "#E5484D";
    public const int MaxRecentColors = 10;

    public bool Enabled { get; set; } = true;
    public EditorTool DefaultTool { get; set; } = EditorTool.Select;
    public bool RememberLastTool { get; set; }
    public EditorTool LastTool { get; set; } = EditorTool.Select;
    public EditorToolbarPlacement ToolbarPlacement { get; set; } = EditorToolbarPlacement.NearSelection;
    public ToolbarIconSize IconSize { get; set; } = ToolbarIconSize.Medium;
    public ToolbarAppearance ToolbarAppearance { get; set; } = ToolbarAppearance.Translucent;

    public string DefaultAnnotationColor { get; set; } = DefaultColor;
    public double DefaultStrokeThickness { get; set; } = 3;
    public double DefaultTextSize { get; set; } = 18;
    public double DefaultHighlighterOpacity { get; set; } = 0.4;
    public double DefaultBlurIntensity { get; set; } = 12;
    public double DefaultPixelSize { get; set; } = 12;

    public bool RememberToolProperties { get; set; } = true;
    /// <summary>Keyed by tool name. Only used while <see cref="RememberToolProperties"/> is on.</summary>
    public Dictionary<string, StoredToolProperties> ToolProperties { get; set; } = [];

    public bool CloseAfterCopy { get; set; } = true;
    public bool CloseAfterSave { get; set; } = true;

    /// <summary>The toolbar tools in display order; a tool that is not listed is hidden.</summary>
    public List<EditorTool> VisibleTools { get; set; } = [.. EditorToolInfo.All];

    public int StepStartNumber { get; set; } = 1;
    public bool RenumberStepsOnDelete { get; set; }
    public bool ShowPropertiesPanel { get; set; } = true;

    /// <summary>Most recent first, as "#RRGGBB" or "#RRGGBBAA".</summary>
    public List<string> RecentColors { get; set; } = [];
    public List<string> CustomColors { get; set; } = [];

    /// <summary>Puts a colour at the front of the recent list. Returns false when the list did not change.</summary>
    public bool RememberColor(Rgba color)
    {
        var hex = color.ToHex();
        if (RecentColors.Count > 0 && RecentColors[0] == hex) return false;
        RecentColors.Remove(hex);
        RecentColors.Insert(0, hex);
        if (RecentColors.Count > MaxRecentColors) RecentColors.RemoveRange(MaxRecentColors, RecentColors.Count - MaxRecentColors);
        return true;
    }

    /// <summary>
    /// Puts a tool that an update introduced on a toolbar that was stored before the tool existed, right after
    /// the tool it follows in the default order, so that an upgrade does not leave it hidden.
    /// </summary>
    internal void AdoptTool(EditorTool tool)
    {
        if (VisibleTools.Contains(tool)) return;
        var index = Array.IndexOf(EditorToolInfo.All, tool);
        var after = index > 0 ? VisibleTools.IndexOf(EditorToolInfo.All[index - 1]) : -1;
        VisibleTools.Insert(index > 0 && after < 0 ? VisibleTools.Count : after + 1, tool);
    }

    internal void Normalize()
    {
        if (!Enum.IsDefined(DefaultTool) || DefaultTool == EditorTool.Eyedropper) DefaultTool = EditorTool.Select;
        if (!Enum.IsDefined(LastTool) || LastTool == EditorTool.Eyedropper) LastTool = DefaultTool;
        if (!Enum.IsDefined(ToolbarPlacement)) ToolbarPlacement = EditorToolbarPlacement.NearSelection;
        if (!Enum.IsDefined(IconSize)) IconSize = ToolbarIconSize.Medium;
        if (!Enum.IsDefined(ToolbarAppearance)) ToolbarAppearance = ToolbarAppearance.Translucent;

        if (!Rgba.TryParse(DefaultAnnotationColor, out _)) DefaultAnnotationColor = DefaultColor;
        DefaultStrokeThickness = Clamp(DefaultStrokeThickness, ToolLimits.MinThickness, ToolLimits.MaxThickness, 3);
        DefaultTextSize = Clamp(DefaultTextSize, ToolLimits.MinFontSize, ToolLimits.MaxFontSize, 18);
        DefaultHighlighterOpacity = Clamp(DefaultHighlighterOpacity, 0.05, 1, 0.4);
        DefaultBlurIntensity = Clamp(DefaultBlurIntensity, ToolLimits.MinEffect, ToolLimits.MaxEffect, 12);
        DefaultPixelSize = Clamp(DefaultPixelSize, ToolLimits.MinEffect, ToolLimits.MaxEffect, 12);
        StepStartNumber = Math.Clamp(StepStartNumber, 0, 9999);

        ToolProperties ??= [];
        foreach (var key in ToolProperties.Keys.ToArray())
            if (ToolProperties[key] is null || !Enum.TryParse<EditorTool>(key, out _)) ToolProperties.Remove(key);

        // Unknown and duplicate entries are dropped; an empty toolbar would leave the editor unusable.
        VisibleTools = VisibleTools is null ? [] : [.. VisibleTools.Where(Enum.IsDefined).Distinct()];
        if (VisibleTools.Count == 0) VisibleTools = [.. EditorToolInfo.All];

        RecentColors = Colors(RecentColors, MaxRecentColors);
        CustomColors = Colors(CustomColors, 24);
    }

    private static List<string> Colors(List<string>? source, int limit) =>
        source is null ? [] : [.. source.Where(c => Rgba.TryParse(c, out _)).Distinct().Take(limit)];

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

public sealed class AppSettings
{
    /// <summary>Version 2 gave the four capture modes their own default shortcuts. Version 3 added the screenshot editor.
    /// Version 4 added the tool that moves the capture region.</summary>
    public const int CurrentSchemaVersion = 4;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public GeneralSettings General { get; set; } = new();
    public ShortcutSettings Shortcuts { get; set; } = new();
    public OutputSettings Output { get; set; } = new();
    public CaptureSettings Capture { get; set; } = new();
    public AppearanceSettings Appearance { get; set; } = new();
    public EditorSettings Editor { get; set; } = new();

    /// <summary>Repairs values that are missing or out of range, for example after a hand edited settings file.</summary>
    public AppSettings Normalize()
    {
        General ??= new();
        Shortcuts ??= new();
        Output ??= new();
        Capture ??= new();
        Appearance ??= new();
        Editor ??= new();
        Editor.Normalize();

        if (!Enum.IsDefined(General.DefaultMode)) General.DefaultMode = CaptureMode.Rectangle;
        if (!Enum.IsDefined(General.LastMode)) General.LastMode = General.DefaultMode;

        Shortcuts.OpenToolbar ??= "";
        Shortcuts.Rectangle ??= "";
        Shortcuts.ActiveWindow ??= "";
        Shortcuts.Application ??= "";
        Shortcuts.Fullscreen ??= "";
        Shortcuts.Custom ??= [];
        if (SchemaVersion < 2) AdoptDefaultModeShortcuts();
        if (SchemaVersion < 4) Editor.AdoptTool(EditorTool.MoveRegion);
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
