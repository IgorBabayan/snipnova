using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Snipnova.Application.Abstractions;
using Snipnova.Application.Hotkeys;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Core.Settings;
using Snipnova.Core.Storage;

namespace Snipnova.Application.ViewModels;

public sealed partial class ShortcutItemViewModel(HotkeyBinding binding, Action<ShortcutItemViewModel> changed) : ObservableObject
{
    public Capture.CaptureTrigger Trigger { get; } = binding.Trigger;
    public string Label { get; } = binding.Label;

    [ObservableProperty] private string _gesture = binding.Gesture;
    [ObservableProperty] private string _message = binding.Message;
    [ObservableProperty] private bool _hasProblem = binding.State is not (HotkeyBindingState.Active or HotkeyBindingState.Unassigned);

    partial void OnGestureChanged(string value) => changed(this);

    [RelayCommand]
    private void Clear() => Gesture = "";

    public void Update(HotkeyBinding binding)
    {
        Message = binding.Message;
        HasProblem = binding.State is not (HotkeyBindingState.Active or HotkeyBindingState.Unassigned);
    }
}

/// <summary>A toolbar tool in the editor settings: whether it is shown, and where in the toolbar.</summary>
public sealed partial class ToolbarToolItemViewModel(EditorTool tool, bool isVisible, Action changed, Action<ToolbarToolItemViewModel, int> move) : ObservableObject
{
    public EditorTool Tool { get; } = tool;
    public string Label { get; } = EditorToolInfo.Label(tool);
    [ObservableProperty] private bool _isVisible = isVisible;

    partial void OnIsVisibleChanged(bool value) => changed();
    [RelayCommand] private void MoveUp() => move(this, -1);
    [RelayCommand] private void MoveDown() => move(this, 1);
}

public sealed partial class SettingsViewModel : ObservableObject, IDisposable
{
    public const string RepositoryUrl = "https://github.com/IgorBabayan/snipnova";

    private readonly ISettingsService _settings;
    private readonly IAutoStartService _autoStart;
    private readonly IDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly IScreenshotStorageService _storage;
    private readonly HotkeyManager _hotkeys;
    private readonly ISystemShortcutOverride _systemOverride;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private bool _loading;

    public SettingsViewModel(
        ISettingsService settings,
        IPlatformCapabilitiesService capabilities,
        IAutoStartService autoStart,
        IDialogService dialogs,
        IShellService shell,
        IScreenshotStorageService storage,
        HotkeyManager hotkeys,
        ISystemShortcutOverride systemOverride)
    {
        _systemOverride = systemOverride;
        _settings = settings;
        _autoStart = autoStart;
        _dialogs = dialogs;
        _shell = shell;
        _storage = storage;
        _hotkeys = hotkeys;
        KeyboardShortcuts = new KeyboardShortcutsViewModel(settings);

        var caps = capabilities.Current;
        PlatformName = caps.Platform;
        CanAutoStart = caps.AutoStart;
        CanIncludeCursor = caps.CursorCapture;
        HotkeysSupported = caps.GlobalHotkeys;
        HotkeyGuidance = caps.HotkeyGuidance;
        CaptureGuidance = caps.CaptureGuidance;
        CaptureModes = Enum.GetValues<CaptureMode>().Where(caps.Supports).ToArray();

        Shortcuts = hotkeys.Bindings.Count > 0
            ? hotkeys.Bindings.Select(b => new ShortcutItemViewModel(b, OnShortcutChanged)).ToArray()
            : HotkeyManager.Validate(settings.Current.Shortcuts).Select(b => new ShortcutItemViewModel(b, OnShortcutChanged)).ToArray();
        hotkeys.BindingsChanged += OnBindingsChanged;
        hotkeys.Received += OnHotkeyReceived;
        ShortcutDiagnostics = BuildDiagnostics(caps, systemOverride);
        UpdateLastReceived();
        _hasSystemOverride = systemOverride.OverriddenShortcut is not null;
        SystemOverrideDescription = systemOverride.Description;
        // Detection reads a system setting that may simply not be recorded, so the repair is offered for the
        // shortcut either way whenever it is the one configured.
        _canRepairShortcut = !_hasSystemOverride
            && systemOverride.RepairableShortcut is { } repairable
            && HotkeyManager.Describe(settings.Current.Shortcuts).Any(s => HotkeyGesture.TryParse(s.Gesture, out var g) && g == repairable);
        RepairOffer = systemOverride.RepairableShortcut is { } shortcut
            ? $"If {shortcut} does nothing, the system may be keeping it. Snipnova can hand it back."
            : "";

        Load();
    }

    /// <summary>Properties that show state rather than hold a setting: changing them must not write settings.</summary>
    private static readonly string[] ViewOnlyProperties =
    [
        nameof(SelectedSection), nameof(IsLossyFormat), nameof(FilenamePreview),
        nameof(LastReceived), nameof(HasSystemOverride), nameof(CanRepairShortcut), nameof(SystemOverrideStatus),
    ];

    public string[] Sections { get; } = ["General", "Shortcuts", "Output", "Capture", "Appearance", "Editor", "Keyboard Shortcuts", "About"];
    public EditorTool[] DefaultTools { get; } = [.. EditorToolInfo.All.Where(t => t != EditorTool.Eyedropper)];
    public EditorToolbarPlacement[] EditorToolbarPlacements { get; } = Enum.GetValues<EditorToolbarPlacement>();
    public ToolbarIconSize[] IconSizes { get; } = Enum.GetValues<ToolbarIconSize>();
    public ToolbarAppearance[] ToolbarAppearances { get; } = Enum.GetValues<ToolbarAppearance>();
    public string[] AnnotationColors { get; } = [EditorSettings.DefaultColor, "#F76B15", "#FFD60A", "#30A46C", "#0090FF", "#7C5CFF", "#FFFFFF", "#000000"];
    /// <summary>Every editor tool in toolbar order; hidden tools stay in the list so they can be shown again.</summary>
    public ObservableCollection<ToolbarToolItemViewModel> ToolbarTools { get; } = [];
    public KeyboardShortcutsViewModel KeyboardShortcuts { get; }
    public CaptureMode[] CaptureModes { get; }
    public ImageFormat[] ImageFormats { get; } = Enum.GetValues<ImageFormat>();
    public int[] Delays { get; } = CaptureSettings.AllowedDelays;
    public ThemePreference[] Themes { get; } = Enum.GetValues<ThemePreference>();
    public ToolbarPosition[] ToolbarPositions { get; } = Enum.GetValues<ToolbarPosition>();
    public string[] AccentColors { get; } = [AppearanceSettings.DefaultAccent, "#2F7BF6", "#0FA3B1", "#22A06B", "#E5892B", "#E5484D", "#D6409F"];
    public ShortcutItemViewModel[] Shortcuts { get; }

    public string PlatformName { get; }
    public bool CanAutoStart { get; }
    public bool CanIncludeCursor { get; }
    public bool HotkeysSupported { get; }
    public string HotkeyGuidance { get; }
    public string CaptureGuidance { get; }
    public bool HasCaptureGuidance => CaptureGuidance.Length > 0;

    /// <summary>A system setting is taking one of the shortcuts for itself and Snipnova can turn it off.</summary>
    public string SystemOverrideDescription { get; }

    /// <summary>What this session can do with global shortcuts, for diagnosing a shortcut that does nothing.</summary>
    public string ShortcutDiagnostics { get; }

    /// <summary>Shown when the platform can hand a shortcut back but is not known to be holding it.</summary>
    public string RepairOffer { get; }
    public string Version { get; } =
        typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
    public string License => "MIT License · Copyright © 2026 Igor Babayan";
    public string SettingsFilePath => _settings.FilePath;

    [ObservableProperty] private int _selectedSection;
    [ObservableProperty] private bool _hasSystemOverride;
    [ObservableProperty] private bool _canRepairShortcut;
    [ObservableProperty] private string _lastReceived = "";
    [ObservableProperty] private string _systemOverrideStatus = "";

    // General
    [ObservableProperty] private bool _launchOnStartup;
    [ObservableProperty] private bool _startMinimized;
    [ObservableProperty] private bool _showTrayIcon;
    [ObservableProperty] private bool _showNotifications;
    [ObservableProperty] private bool _rememberLastMode;
    [ObservableProperty] private CaptureMode _defaultMode;

    // Output
    [ObservableProperty] private bool _copyToClipboard;
    [ObservableProperty] private bool _saveToFile;
    [ObservableProperty] private string _directory = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsLossyFormat), nameof(FilenamePreview))] private ImageFormat _format;
    [ObservableProperty] private int _quality;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FilenamePreview))] private string _filenamePattern = "";
    [ObservableProperty] private bool _askWhereToSave;

    // Capture
    [ObservableProperty] private bool _includeCursor;
    [ObservableProperty] private bool _showDimensions;
    [ObservableProperty] private bool _showCrosshair;
    [ObservableProperty] private double _overlayOpacity;
    [ObservableProperty] private bool _enableMagnifier;
    [ObservableProperty] private int _delaySeconds;

    // Appearance
    [ObservableProperty] private ThemePreference _theme;
    [ObservableProperty] private string _accentColor = AppearanceSettings.DefaultAccent;
    [ObservableProperty] private bool _enableAnimations;
    [ObservableProperty] private ToolbarPosition _toolbarPosition;

    // Editor
    [ObservableProperty] private bool _editorEnabled;
    [ObservableProperty] private EditorTool _defaultTool;
    [ObservableProperty] private bool _rememberLastTool;
    [ObservableProperty] private EditorToolbarPlacement _editorToolbarPlacement;
    [ObservableProperty] private ToolbarIconSize _iconSize;
    [ObservableProperty] private ToolbarAppearance _toolbarAppearance;
    [ObservableProperty] private string _defaultAnnotationColor = EditorSettings.DefaultColor;
    [ObservableProperty] private double _defaultStrokeThickness;
    [ObservableProperty] private double _defaultTextSize;
    [ObservableProperty] private double _defaultHighlighterOpacity;
    [ObservableProperty] private double _defaultBlurIntensity;
    [ObservableProperty] private double _defaultPixelSize;
    [ObservableProperty] private bool _rememberToolProperties;
    [ObservableProperty] private bool _closeAfterCopy;
    [ObservableProperty] private bool _closeAfterSave;
    [ObservableProperty] private bool _renumberStepsOnDelete;

    public bool IsLossyFormat => Format.IsLossy();
    public string FilenamePreview => Core.Storage.FilenamePattern.FormatWithExtension(FilenamePattern, DateTime.Now, Format);

    [RelayCommand]
    private async Task BrowseDirectoryAsync()
    {
        var picked = await _dialogs.PickFolderAsync(Directory);
        if (!string.IsNullOrEmpty(picked)) Directory = picked;
    }

    [RelayCommand]
    private void ResetDirectory()
    {
        _settings.Current.Output.Directory = null;
        Directory = _storage.ResolveDirectory(_settings.Current.Output);
    }

    [RelayCommand]
    private void OpenScreenshotFolder()
    {
        var path = _storage.ResolveDirectory(_settings.Current.Output);
        System.IO.Directory.CreateDirectory(path);
        _shell.OpenFolder(path);
    }

    [RelayCommand]
    private void FixSystemOverride()
    {
        if (!_systemOverride.TryDisable())
        {
            SystemOverrideStatus = "The setting could not be changed here. Please turn it off in your system settings.";
            return;
        }

        // The shortcut can be registered again now; the binding list refreshes with it.
        _hotkeys.Apply();
        HasSystemOverride = _systemOverride.OverriddenShortcut is not null;
        CanRepairShortcut = false;
        SystemOverrideStatus = HasSystemOverride
            ? "The setting is still in place. Please turn it off in your system settings."
            : "Done. If the shortcut still does nothing, sign out and back in.";
    }

    [RelayCommand] private void SetAccent(string color) => AccentColor = color;
    [RelayCommand] private void SetAnnotationColor(string color) => DefaultAnnotationColor = color;

    [RelayCommand]
    private void ResetToolbarTools()
    {
        _settings.Current.Editor.VisibleTools = [.. EditorToolInfo.All];
        LoadToolbarTools();
        _ = _settings.SaveAsync();
    }

    private void LoadToolbarTools()
    {
        var visible = _settings.Current.Editor.VisibleTools;
        ToolbarTools.Clear();
        // Shown tools first, in their order; hidden ones follow in the default order.
        foreach (var tool in visible.Concat(EditorToolInfo.All.Except(visible)))
            ToolbarTools.Add(new ToolbarToolItemViewModel(tool, visible.Contains(tool), OnToolbarToolsChanged, MoveToolbarTool));
    }

    private void MoveToolbarTool(ToolbarToolItemViewModel item, int offset)
    {
        var from = ToolbarTools.IndexOf(item);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= ToolbarTools.Count) return;
        ToolbarTools.Move(from, to);
        OnToolbarToolsChanged();
    }

    private void OnToolbarToolsChanged()
    {
        if (_loading) return;
        Store();
        _ = _settings.SaveAsync();
    }
    [RelayCommand] private void OpenRepository() => _shell.OpenUrl(RepositoryUrl);
    [RelayCommand] private void ReportIssue() => _shell.OpenUrl(RepositoryUrl + "/issues/new");

    public void Dispose()
    {
        _hotkeys.BindingsChanged -= OnBindingsChanged;
        _hotkeys.Received -= OnHotkeyReceived;
    }

    private static string BuildDiagnostics(PlatformCapabilities capabilities, ISystemShortcutOverride systemOverride)
    {
        var parts = new List<string>(3)
        {
            capabilities.Platform,
            capabilities.GlobalHotkeys ? "global shortcuts supported" : "global shortcuts not available",
        };
        if (systemOverride.OverriddenShortcut is { } taken) parts.Add($"the system is taking {taken}");
        if (systemOverride.SystemStatus.Length > 0) parts.Add(systemOverride.SystemStatus);
        return string.Join(" · ", parts);
    }

    private void OnHotkeyReceived()
    {
        if (_context is not null && SynchronizationContext.Current != _context) _context.Post(_ => UpdateLastReceived(), null);
        else UpdateLastReceived();
    }

    private void UpdateLastReceived() => LastReceived = _hotkeys.LastReceived is { } received
        ? $"Last shortcut received: {received.Label} at {received.At:HH:mm:ss}"
        : "No shortcut has reached Snipnova yet. Press one now to test it.";

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is null || Array.IndexOf(ViewOnlyProperties, e.PropertyName) >= 0) return;

        if (e.PropertyName is nameof(CopyToClipboard) && !CopyToClipboard && !SaveToFile) { SaveToFile = true; return; }
        if (e.PropertyName is nameof(SaveToFile) && !SaveToFile && !CopyToClipboard) { CopyToClipboard = true; return; }

        if (e.PropertyName == nameof(LaunchOnStartup) && CanAutoStart)
        {
            try { _autoStart.SetEnabled(LaunchOnStartup); }
            catch { /* reflected by the next Load; the setting itself is still stored */ }
        }

        Store();
        _ = _settings.SaveAsync();
    }

    private void Load()
    {
        _loading = true;
        var s = _settings.Current;
        LaunchOnStartup = CanAutoStart && SafeIsAutoStartEnabled(s.General.LaunchOnStartup);
        StartMinimized = s.General.StartMinimized;
        ShowTrayIcon = s.General.ShowTrayIcon;
        ShowNotifications = s.General.ShowNotifications;
        RememberLastMode = s.General.RememberLastMode;
        DefaultMode = CaptureModes.Contains(s.General.DefaultMode) ? s.General.DefaultMode : CaptureMode.Rectangle;

        CopyToClipboard = s.Output.CopyToClipboard;
        SaveToFile = s.Output.SaveToFile;
        Directory = _storage.ResolveDirectory(s.Output);
        Format = s.Output.Format;
        Quality = s.Output.Quality;
        FilenamePattern = s.Output.FilenamePattern;
        AskWhereToSave = s.Output.AskWhereToSave;

        IncludeCursor = s.Capture.IncludeCursor && CanIncludeCursor;
        ShowDimensions = s.Capture.ShowDimensions;
        ShowCrosshair = s.Capture.ShowCrosshair;
        OverlayOpacity = s.Capture.OverlayOpacity;
        EnableMagnifier = s.Capture.EnableMagnifier;
        DelaySeconds = s.Capture.DelaySeconds;

        Theme = s.Appearance.Theme;
        AccentColor = s.Appearance.AccentColor;
        EnableAnimations = s.Appearance.EnableAnimations;
        ToolbarPosition = s.Appearance.ToolbarPosition;

        var e = s.Editor;
        EditorEnabled = e.Enabled;
        DefaultTool = e.DefaultTool;
        RememberLastTool = e.RememberLastTool;
        EditorToolbarPlacement = e.ToolbarPlacement;
        IconSize = e.IconSize;
        ToolbarAppearance = e.ToolbarAppearance;
        DefaultAnnotationColor = e.DefaultAnnotationColor;
        DefaultStrokeThickness = e.DefaultStrokeThickness;
        DefaultTextSize = e.DefaultTextSize;
        DefaultHighlighterOpacity = e.DefaultHighlighterOpacity;
        DefaultBlurIntensity = e.DefaultBlurIntensity;
        DefaultPixelSize = e.DefaultPixelSize;
        RememberToolProperties = e.RememberToolProperties;
        CloseAfterCopy = e.CloseAfterCopy;
        CloseAfterSave = e.CloseAfterSave;
        RenumberStepsOnDelete = e.RenumberStepsOnDelete;
        LoadToolbarTools();
        _loading = false;
    }

    private void Store()
    {
        var s = _settings.Current;
        s.General.LaunchOnStartup = LaunchOnStartup;
        s.General.StartMinimized = StartMinimized;
        s.General.ShowTrayIcon = ShowTrayIcon;
        s.General.ShowNotifications = ShowNotifications;
        s.General.RememberLastMode = RememberLastMode;
        s.General.DefaultMode = DefaultMode;

        s.Output.CopyToClipboard = CopyToClipboard;
        s.Output.SaveToFile = SaveToFile;
        // Keep "default directory" symbolic so it follows the system pictures folder.
        var defaultDirectory = _storage.ResolveDirectory(new OutputSettings());
        s.Output.Directory = string.IsNullOrWhiteSpace(Directory) || Directory == defaultDirectory ? null : Directory;
        s.Output.Format = Format;
        s.Output.Quality = Quality;
        s.Output.FilenamePattern = FilenamePattern;
        s.Output.AskWhereToSave = AskWhereToSave;

        s.Capture.IncludeCursor = IncludeCursor;
        s.Capture.ShowDimensions = ShowDimensions;
        s.Capture.ShowCrosshair = ShowCrosshair;
        s.Capture.OverlayOpacity = OverlayOpacity;
        s.Capture.EnableMagnifier = EnableMagnifier;
        s.Capture.DelaySeconds = DelaySeconds;

        s.Appearance.Theme = Theme;
        s.Appearance.AccentColor = AccentColor;
        s.Appearance.EnableAnimations = EnableAnimations;
        s.Appearance.ToolbarPosition = ToolbarPosition;

        var e = s.Editor;
        e.Enabled = EditorEnabled;
        e.DefaultTool = DefaultTool;
        e.RememberLastTool = RememberLastTool;
        e.ToolbarPlacement = EditorToolbarPlacement;
        e.IconSize = IconSize;
        e.ToolbarAppearance = ToolbarAppearance;
        // A new default only reaches a tool that has no remembered properties, so those are dropped with it.
        if (e.DefaultAnnotationColor != DefaultAnnotationColor || e.DefaultStrokeThickness != DefaultStrokeThickness ||
            e.DefaultTextSize != DefaultTextSize || e.DefaultHighlighterOpacity != DefaultHighlighterOpacity ||
            e.DefaultBlurIntensity != DefaultBlurIntensity || e.DefaultPixelSize != DefaultPixelSize) e.ToolProperties.Clear();
        e.DefaultAnnotationColor = DefaultAnnotationColor;
        e.DefaultStrokeThickness = Math.Round(DefaultStrokeThickness);
        e.DefaultTextSize = Math.Round(DefaultTextSize);
        e.DefaultHighlighterOpacity = DefaultHighlighterOpacity;
        e.DefaultBlurIntensity = Math.Round(DefaultBlurIntensity);
        e.DefaultPixelSize = Math.Round(DefaultPixelSize);
        e.RememberToolProperties = RememberToolProperties;
        if (!RememberToolProperties) e.ToolProperties.Clear();
        e.CloseAfterCopy = CloseAfterCopy;
        e.CloseAfterSave = CloseAfterSave;
        e.RenumberStepsOnDelete = RenumberStepsOnDelete;
        if (ToolbarTools.Count > 0) e.VisibleTools = [.. ToolbarTools.Where(t => t.IsVisible).Select(t => t.Tool)];

        var sc = s.Shortcuts;
        foreach (var item in Shortcuts)
        {
            var text = HotkeyGesture.TryParse(item.Gesture, out var g) ? g.ToString() : "";
            switch (item.Trigger)
            {
                case Capture.CaptureTrigger.Toolbar: sc.OpenToolbar = text; break;
                case Capture.CaptureTrigger.Rectangle: sc.Rectangle = text; break;
                case Capture.CaptureTrigger.ActiveWindow: sc.ActiveWindow = text; break;
                case Capture.CaptureTrigger.Application: sc.Application = text; break;
                case Capture.CaptureTrigger.Fullscreen: sc.Fullscreen = text; break;
            }
        }

        s.Normalize();
    }

    private void OnShortcutChanged(ShortcutItemViewModel item)
    {
        if (_loading) return;
        Store();
        _ = _settings.SaveAsync();
    }

    private void OnBindingsChanged()
    {
        if (_context is not null && SynchronizationContext.Current != _context) _context.Post(_ => ApplyBindings(), null);
        else ApplyBindings();
    }

    private void ApplyBindings()
    {
        foreach (var binding in _hotkeys.Bindings)
            Shortcuts.FirstOrDefault(s => s.Trigger == binding.Trigger)?.Update(binding);
    }

    private bool SafeIsAutoStartEnabled(bool fallback)
    {
        try { return _autoStart.IsEnabled(); }
        catch { return fallback; }
    }
}
