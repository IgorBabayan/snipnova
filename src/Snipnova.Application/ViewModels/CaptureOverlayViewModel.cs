using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Snipnova.Application.Editing;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Core.Selection;
using Snipnova.Core.Settings;

namespace Snipnova.Application.ViewModels;

/// <summary>A monitor together with the part of the captured frame that shows it.</summary>
public sealed record OverlayMonitor(MonitorInfo Monitor, ScreenRect FrameRect);

/// <summary>
/// State and behaviour of one capture overlay session. Every coordinate is expressed in frame pixels;
/// the views translate pointer positions before calling in.
/// </summary>
public sealed partial class CaptureOverlayViewModel : ObservableObject
{
    private readonly TaskCompletionSource<CaptureSelection?> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly IReadOnlyList<WindowInfo> _windows;
    private readonly ScreenRect[] _windowFrameRects;
    private readonly WindowInfo? _activeWindow;
    private readonly PlatformCapabilities _capabilities;
    private readonly ITextMeasurer _textMeasurer;
    private readonly Func<IReadOnlyList<string>> _fontFamilies;
    private CaptureMode _editMode;
    private WindowInfo? _editWindow;
    private ScreenRect _editWindowRect;
    private bool _sessionSettingsDirty;

    public CaptureOverlayViewModel(
        CapturedFrame frame,
        IReadOnlyList<MonitorInfo> monitors,
        IReadOnlyList<WindowInfo> windows,
        WindowInfo? activeWindow,
        PlatformCapabilities capabilities,
        AppSettings settings,
        CaptureMode initialMode,
        ScreenPoint? cursor,
        ITextMeasurer? textMeasurer = null,
        Func<IReadOnlyList<string>>? fontFamilies = null)
    {
        _textMeasurer = textMeasurer ?? new ApproximateTextMeasurer();
        _fontFamilies = fontFamilies ?? (() => [TextAnnotation.DefaultFontFamily]);
        Shortcuts = new ShortcutManager(settings.Shortcuts.Custom);
        _magnifierEnabled = settings.Capture.EnableMagnifier;
        Frame = frame;
        _windows = windows;
        _activeWindow = activeWindow;
        _capabilities = capabilities;
        Settings = settings;
        Editor = new SelectionEditor(frame.FrameBounds);

        var list = new OverlayMonitor[monitors.Count];
        for (var i = 0; i < list.Length; i++)
            list[i] = new OverlayMonitor(monitors[i], frame.ToFrame(monitors[i].Bounds).Intersect(frame.FrameBounds));
        Monitors = list;

        _windowFrameRects = new ScreenRect[windows.Count];
        for (var i = 0; i < _windowFrameRects.Length; i++)
            _windowFrameRects[i] = frame.ToFrame(windows[i].Bounds).Intersect(frame.FrameBounds);

        ToolbarMonitor = list.FirstOrDefault(m => cursor is { } c && m.Monitor.Bounds.Contains(c))
            ?? list.FirstOrDefault(m => m.Monitor.IsPrimary)
            ?? list[0];

        _copyToClipboard = settings.Output.CopyToClipboard || !settings.Output.SaveToFile;
        _saveToFile = settings.Output.SaveToFile;
        _mode = capabilities.Supports(initialMode) && initialMode != CaptureMode.ActiveWindow ? initialMode : CaptureMode.Rectangle;
        UpdateHint();
    }

    public CapturedFrame Frame { get; }
    public AppSettings Settings { get; }
    public SelectionEditor Editor { get; }
    public IReadOnlyList<OverlayMonitor> Monitors { get; }
    public OverlayMonitor ToolbarMonitor { get; }
    public Task<CaptureSelection?> Completion => _completion.Task;
    public bool IsCompleted => _completion.Task.IsCompleted;
    public bool SettingsRequested { get; private set; }
    public ShortcutManager Shortcuts { get; }

    /// <summary>The screenshot editor; null until an area has been selected, and always null when the editor is turned off.</summary>
    public ScreenshotEditorViewModel? Annotator { get; private set; }

    /// <summary>
    /// Delivers a screenshot while the overlay stays open, for export actions that are configured not to close
    /// the editor. Set by whoever runs the session; without it every export finishes the capture.
    /// </summary>
    public Func<CaptureSelection, Task>? InPlaceExport { get; set; }

    /// <summary>Puts text on the clipboard (the colour under the cursor).</summary>
    public Action<string>? CopyText { get; set; }

    /// <summary>True when this session changed settings that should be written to disk once it is over.</summary>
    public bool SettingsDirty => _sessionSettingsDirty || Annotator is { SettingsDirty: true };

    /// <summary>The area that stays undimmed: the capture region, or the window or display under the pointer.</summary>
    public ScreenRect FocusRect => IsRegionSelection ? Editor.Selection : Highlight;

    /// <summary>True when the focus area is a region the user can adjust, as opposed to a hover highlight.</summary>
    public bool IsRegionSelection => IsEditing || Mode == CaptureMode.Rectangle;

    /// <summary>The monitor whose overlay window shows the editing toolbar: the one holding the region's bottom-right corner.</summary>
    public OverlayMonitor EditorMonitor
    {
        get
        {
            var s = Editor.Selection;
            var corner = new ScreenPoint(Math.Max(s.X, s.Right - 1), Math.Max(s.Y, s.Bottom - 1));
            OverlayMonitor? best = null;
            long bestArea = -1;
            foreach (var monitor in Monitors)
            {
                if (monitor.FrameRect.Contains(corner)) return monitor;
                var area = monitor.FrameRect.Intersect(s).Area;
                if (area > bestArea) (best, bestArea) = (monitor, area);
            }

            return best ?? ToolbarMonitor;
        }
    }

    public bool CanCaptureActiveWindow => _capabilities.Supports(CaptureMode.ActiveWindow);
    public bool CanCaptureApplication => _capabilities.Supports(CaptureMode.Application);
    public string ActiveWindowToolTip => _capabilities.UnavailableReason(CaptureMode.ActiveWindow) ?? "Active window (W)";
    public string ApplicationToolTip => _capabilities.UnavailableReason(CaptureMode.Application) ?? "Application window (A)";
    public bool HasMultipleMonitors => Monitors.Count > 1;

    /// <summary>Raised whenever something the overlay surfaces draw has changed.</summary>
    public event Action? VisualChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRectangle), nameof(IsApplication), nameof(IsFullscreen), nameof(CanCaptureAllMonitors))]
    private CaptureMode _mode;

    [ObservableProperty] private bool _copyToClipboard;
    [ObservableProperty] private bool _saveToFile;
    [ObservableProperty] private string _hint = "";
    [ObservableProperty] private bool _hasSelection;
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private bool _magnifierEnabled;

    /// <summary>The window or monitor under the pointer in application and fullscreen mode.</summary>
    public ScreenRect Highlight { get; private set; }
    public WindowInfo? HoveredWindow { get; private set; }
    public ScreenPoint Pointer { get; private set; }
    public bool PointerKnown { get; private set; }
    public SelectionHandle HoverHandle { get; private set; }

    public bool IsRectangle => Mode == CaptureMode.Rectangle;
    public bool IsApplication => Mode == CaptureMode.Application;
    public bool IsFullscreen => Mode == CaptureMode.Fullscreen;
    public bool CanCaptureAllMonitors => IsFullscreen && HasMultipleMonitors;

    /// <summary>Tolerance, in frame pixels, for grabbing selection edges.</summary>
    public int HandleTolerance { get; set; } = 8;

    [RelayCommand]
    private void SelectMode(CaptureMode mode)
    {
        if (IsEditing || !_capabilities.Supports(mode)) return;
        if (mode == CaptureMode.ActiveWindow)
        {
            // Active window capture needs no further input.
            if (_activeWindow is null)
            {
                Hint = "No active window was found";
                return;
            }

            var rect = Frame.ToFrame(_activeWindow.Bounds).Intersect(Frame.FrameBounds);
            if (!rect.IsEmpty) Select(CaptureMode.ActiveWindow, rect, _activeWindow);
            return;
        }

        Mode = mode;
    }

    partial void OnModeChanged(CaptureMode value)
    {
        Editor.Clear();
        HasSelection = false;
        HoverHandle = SelectionHandle.None;
        UpdateHover();
        UpdateHint();
        VisualChanged?.Invoke();
    }

    partial void OnCopyToClipboardChanged(bool value)
    {
        if (!value && !SaveToFile) SaveToFile = true;
    }

    partial void OnSaveToFileChanged(bool value)
    {
        if (!value && !CopyToClipboard) CopyToClipboard = true;
    }

    [RelayCommand]
    private void Confirm()
    {
        if (IsEditing) Export(EditorExportAction.Confirm);
        else if (Mode == CaptureMode.Rectangle && Editor.HasSelection)
            Complete(new CaptureSelection(Mode, Editor.Selection, null, CopyToClipboard, SaveToFile));
    }

    /// <summary>
    /// Ctrl+C: finishes the capture with the clipboard as its only target, whatever the toolbar toggles say.
    /// Copies the selection, the hovered window or the hovered display depending on the mode; returns false
    /// when there is nothing to copy yet.
    /// </summary>
    public bool CopySelection() => CompleteOneOff(copy: true, saveAs: false, "Ctrl+C to copy");

    /// <summary>
    /// Ctrl+S and Ctrl+Shift+S: finishes the capture with a file as its only target, whatever the toolbar toggles
    /// say. Ctrl+S saves the way the output settings describe; <paramref name="saveAs"/> always asks where to
    /// save. Takes the same area as <see cref="CopySelection"/> and returns false when there is none yet.
    /// </summary>
    public bool SaveSelection(bool saveAs = false) =>
        CompleteOneOff(copy: false, saveAs, saveAs ? "Ctrl+Shift+S to save" : "Ctrl+S to save");

    private bool CompleteOneOff(bool copy, bool saveAs, string action)
    {
        if (IsEditing)
        {
            Export(copy ? EditorExportAction.Copy : saveAs ? EditorExportAction.SaveAs : EditorExportAction.QuickSave);
            return true;
        }

        ScreenRect rect;
        WindowInfo? window = null;
        switch (Mode)
        {
            case CaptureMode.Rectangle when Editor.HasSelection && !Editor.IsDragging:
                rect = Editor.Selection;
                break;
            case CaptureMode.Application when HoveredWindow is not null && !Highlight.IsEmpty:
                rect = Highlight;
                window = HoveredWindow;
                break;
            // Without a pointer position the display that shows the toolbar is the one the user is looking at.
            case CaptureMode.Fullscreen:
                rect = Highlight.IsEmpty ? ToolbarMonitor.FrameRect : Highlight;
                break;
            default:
                Hint = Mode == CaptureMode.Rectangle ? $"Select an area first, then press {action} it" : $"Point at a window, then press {action} it";
                return false;
        }

        if (rect.IsEmpty) return false;
        Complete(new CaptureSelection(Mode, rect, window, CopyToClipboard: copy, SaveToFile: !copy, RememberOutput: false, SaveAs: saveAs));
        return true;
    }

    [RelayCommand]
    private void CaptureAllMonitors() => Select(CaptureMode.Fullscreen, Frame.FrameBounds, null);

    /// <summary>
    /// An area was chosen. With the editor enabled it becomes the capture region and can be annotated;
    /// without it the capture finishes right away, as it always did.
    /// </summary>
    private void Select(CaptureMode mode, ScreenRect rect, WindowInfo? window)
    {
        if (rect.IsEmpty) return;
        if (!Settings.Editor.Enabled)
        {
            Complete(new CaptureSelection(mode, rect, window, CopyToClipboard, SaveToFile));
            return;
        }

        BeginEditing(mode, rect, window);
    }

    private void BeginEditing(CaptureMode mode, ScreenRect rect, WindowInfo? window)
    {
        if (IsEditing) return;
        Editor.End();
        Editor.Set(rect);
        _editMode = mode;
        _editWindow = window;
        _editWindowRect = Editor.Selection;
        Highlight = ScreenRect.Empty;
        HoveredWindow = null;
        HoverHandle = SelectionHandle.None;
        HasSelection = Editor.HasSelection;

        var annotator = new ScreenshotEditorViewModel(Frame, Editor, Settings, Shortcuts, _textMeasurer, _fontFamilies, DisplayOf)
        {
            HandleTolerance = HandleTolerance,
        };
        annotator.VisualChanged += () =>
        {
            HasSelection = Editor.HasSelection;
            VisualChanged?.Invoke();
        };
        annotator.ExportRequested += Export;
        annotator.CancelRequested += Cancel;
        annotator.ShortcutPassthrough += id => ExecuteShortcut(id);
        Annotator = annotator;
        OnPropertyChanged(nameof(Annotator));
        IsEditing = true;
        UpdateHint();
        VisualChanged?.Invoke();
    }

    /// <summary>The display that shows most of the given area; Ctrl+Shift+A selects it as the capture region.</summary>
    private ScreenRect DisplayOf(ScreenRect area)
    {
        var best = ToolbarMonitor.FrameRect;
        long bestArea = 0;
        foreach (var monitor in Monitors)
        {
            var shared = monitor.FrameRect.Intersect(area).Area;
            if (shared > bestArea) (best, bestArea) = (monitor.FrameRect, shared);
        }

        return best;
    }

    /// <summary>Turns an export action of the editor into the selection that describes what to deliver.</summary>
    private void Export(EditorExportAction action)
    {
        if (!IsEditing || Annotator is not { } annotator || !Editor.HasSelection) return;
        var rect = Editor.Selection;
        var drawn = annotator.Document.Annotations.Snapshot();
        IReadOnlyList<Annotation>? annotations = drawn.Length == 0 ? null : drawn;
        // An unedited window can still be captured natively, which also works when it is covered.
        var window = annotations is null && rect == _editWindowRect ? _editWindow : null;
        var editor = Settings.Editor;

        var (selection, close) = action switch
        {
            EditorExportAction.Copy => (Create(copy: true, save: false, remember: false), editor.CloseAfterCopy),
            EditorExportAction.QuickSave => (Create(copy: false, save: true, remember: false), editor.CloseAfterSave),
            // The Save As dialog cannot be shown above the overlay, so this action always closes the editor first.
            EditorExportAction.SaveAs => (Create(copy: false, save: true, remember: false) with { SaveAs = true }, true),
            EditorExportAction.CopyAndSave => (Create(copy: true, save: true, remember: false), editor.CloseAfterCopy && editor.CloseAfterSave),
            EditorExportAction.Pin => (Create(copy: false, save: false, remember: false) with { Pin = true }, true),
            EditorExportAction.OpenExternal => (Create(copy: false, save: false, remember: false) with { OpenExternal = true }, true),
            _ => (Create(CopyToClipboard, SaveToFile, remember: true), true),
        };

        if (close || InPlaceExport is null) Complete(selection);
        else _ = InPlaceExport(selection);

        CaptureSelection Create(bool copy, bool save, bool remember) =>
            new(_editMode, rect, window, copy, save, remember, Annotations: annotations);
    }

    /// <summary>
    /// Handles a key press through the shortcut manager. Returns false when the key is not a shortcut in the
    /// current context, so it can reach whatever control has the focus.
    /// </summary>
    public bool HandleKey(HotkeyGesture gesture)
    {
        if (IsEditing && Annotator is { } annotator) return annotator.HandleKey(gesture);

        ReadOnlySpan<ShortcutContext> contexts = [ShortcutContext.Capture, ShortcutContext.Editing];
        if (Shortcuts.Resolve(gesture, contexts) is { } id && ExecuteShortcut(id)) return true;

        // Before the editor opens, arrows adjust the selection directly: Ctrl moves in larger steps, Shift resizes.
        var step = gesture.Modifiers.HasFlag(HotkeyModifiers.Control) ? 10 : 1;
        var resize = gesture.Modifiers.HasFlag(HotkeyModifiers.Shift);
        switch (gesture.Key)
        {
            case "Left": Adjust(-step, 0, resize); return true;
            case "Right": Adjust(step, 0, resize); return true;
            case "Up": Adjust(0, -step, resize); return true;
            case "Down": Adjust(0, step, resize); return true;
            default: return false;
        }
    }

    /// <summary>Runs a shortcut that belongs to the session rather than to the editor. Returns false for any other.</summary>
    private bool ExecuteShortcut(string id)
    {
        switch (id)
        {
            case ShortcutIds.Cancel: Cancel(); break;
            case ShortcutIds.Confirm: Confirm(); break;
            case ShortcutIds.CaptureRectangle: SelectMode(CaptureMode.Rectangle); break;
            case ShortcutIds.CaptureActiveWindow: SelectMode(CaptureMode.ActiveWindow); break;
            case ShortcutIds.CaptureApplication: SelectMode(CaptureMode.Application); break;
            case ShortcutIds.CaptureFullscreen: SelectMode(CaptureMode.Fullscreen); break;
            case ShortcutIds.CaptureToggleCopy: CopyToClipboard = !CopyToClipboard; break;
            case ShortcutIds.CaptureToggleSave: SaveToFile = !SaveToFile; break;
            case ShortcutIds.CaptureSelectAll: SelectAll(); break;
            case ShortcutIds.Copy: CopySelection(); break;
            case ShortcutIds.QuickSave: SaveSelection(); break;
            case ShortcutIds.SaveAs: SaveSelection(saveAs: true); break;
            case ShortcutIds.ToggleMagnifier:
                MagnifierEnabled = !MagnifierEnabled;
                Settings.Capture.EnableMagnifier = MagnifierEnabled;
                _sessionSettingsDirty = true;
                VisualChanged?.Invoke();
                break;
            case ShortcutIds.CopyColor:
                if (!PointerKnown) break;
                CopyText?.Invoke(PointerColor.ToHex());
                Hint = $"Copied {PointerColor.ToHex()}";
                break;
            default:
                return false;
        }

        return true;
    }

    /// <summary>The colour of the screenshot under the pointer.</summary>
    public Rgba PointerColor
    {
        get
        {
            var (r, g, b) = Frame.Pixels.GetPixel(Pointer.X, Pointer.Y);
            return new Rgba(r, g, b);
        }
    }

    [RelayCommand]
    public void Cancel() => _completion.TrySetResult(null);

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsRequested = true;
        Cancel();
    }

    public void OnPointerPressed(ScreenPoint p, PointerModifiers modifiers = PointerModifiers.None, int clickCount = 1)
    {
        SetPointer(p);
        if (IsEditing)
        {
            Annotator!.OnPointerPressed(new PointD(p.X, p.Y), modifiers, clickCount);
            return;
        }

        if (clickCount >= 2)
        {
            OnDoubleClick(p);
            return;
        }

        switch (Mode)
        {
            case CaptureMode.Rectangle:
                var handle = Editor.HitTest(p, HandleTolerance);
                if (handle == SelectionHandle.None) Editor.BeginCreate(p);
                else Editor.BeginDrag(handle, p);
                break;
            case CaptureMode.Application when HoveredWindow is not null && !Highlight.IsEmpty:
                Select(Mode, Highlight, HoveredWindow);
                return;
            case CaptureMode.Fullscreen when !Highlight.IsEmpty:
                Select(Mode, Highlight, null);
                return;
        }

        VisualChanged?.Invoke();
    }

    public void OnPointerMoved(ScreenPoint p, PointerModifiers modifiers = PointerModifiers.None)
    {
        SetPointer(p);
        if (IsEditing)
        {
            Annotator!.OnPointerMoved(new PointD(p.X, p.Y), modifiers);
            return;
        }

        if (Mode == CaptureMode.Rectangle)
        {
            if (Editor.IsDragging)
            {
                Editor.Update(p);
                HasSelection = Editor.HasSelection;
            }
            else
            {
                HoverHandle = Editor.HitTest(p, HandleTolerance);
            }
        }
        else
        {
            UpdateHover();
        }

        VisualChanged?.Invoke();
    }

    public void OnPointerReleased(ScreenPoint p, PointerModifiers modifiers = PointerModifiers.None)
    {
        if (IsEditing)
        {
            Annotator!.OnPointerReleased(new PointD(p.X, p.Y), modifiers);
            return;
        }

        if (Mode != CaptureMode.Rectangle || !Editor.IsDragging) return;
        Editor.Update(p);
        Editor.End();
        // A plain click (no drag) must not leave a one pixel selection behind.
        if (Editor.Selection.Width < 3 && Editor.Selection.Height < 3) Editor.Clear();
        HasSelection = Editor.HasSelection;
        HoverHandle = Editor.HitTest(p, HandleTolerance);
        UpdateHint();
        // The selected area can be annotated straight away, without a separate confirmation step.
        if (Editor.HasSelection && Settings.Editor.Enabled) BeginEditing(CaptureMode.Rectangle, Editor.Selection, null);
        VisualChanged?.Invoke();
    }

    public void OnDoubleClick(ScreenPoint p)
    {
        if (Mode == CaptureMode.Rectangle && Editor.HasSelection && Editor.Selection.Contains(p)) Confirm();
    }

    public void OnPointerLeft()
    {
        if (Editor.IsDragging || Annotator is { Interaction: not EditorInteraction.None }) return;
        PointerKnown = false;
        VisualChanged?.Invoke();
    }

    /// <summary>Keyboard adjustment: arrows move the selection, with <paramref name="resize"/> they resize it.</summary>
    public void Adjust(int dx, int dy, bool resize)
    {
        if (Mode != CaptureMode.Rectangle || !Editor.HasSelection) return;
        if (resize) Editor.Resize(dx, dy);
        else Editor.Nudge(dx, dy);
        VisualChanged?.Invoke();
    }

    public void SelectAll()
    {
        if (Mode != CaptureMode.Rectangle || IsEditing) return;
        Editor.Set(Frame.FrameBounds);
        HasSelection = true;
        UpdateHint();
        if (Settings.Editor.Enabled) BeginEditing(CaptureMode.Rectangle, Editor.Selection, null);
        VisualChanged?.Invoke();
    }

    private void Complete(CaptureSelection selection) => _completion.TrySetResult(selection);

    private void SetPointer(ScreenPoint p)
    {
        Pointer = p;
        PointerKnown = true;
    }

    private void UpdateHover()
    {
        HoveredWindow = null;
        Highlight = ScreenRect.Empty;
        if (!PointerKnown) return;

        if (Mode == CaptureMode.Application)
        {
            for (var i = 0; i < _windowFrameRects.Length; i++)
            {
                if (!_windowFrameRects[i].Contains(Pointer)) continue;
                HoveredWindow = _windows[i];
                Highlight = _windowFrameRects[i];
                return;
            }
        }
        else if (Mode == CaptureMode.Fullscreen)
        {
            for (var i = 0; i < Monitors.Count; i++)
            {
                if (!Monitors[i].FrameRect.Contains(Pointer)) continue;
                Highlight = Monitors[i].FrameRect;
                return;
            }
        }
    }

    private void UpdateHint() => Hint = IsEditing ? EditingHint() : Mode switch
    {
        CaptureMode.Rectangle when Editor.HasSelection => "Enter or double-click to capture · Ctrl+C to copy · Ctrl+S to save · drag to adjust · Esc to cancel",
        CaptureMode.Rectangle => "Drag to select an area · Esc to cancel",
        CaptureMode.Application => "Click a window to capture it · Esc to cancel",
        CaptureMode.Fullscreen => HasMultipleMonitors ? "Click a display to capture it · Esc to cancel" : "Click to capture the display · Esc to cancel",
        _ => "",
    };

    private string EditingHint()
    {
        string Key(string id) => Shortcuts.Display(id);
        return $"{Key(ShortcutIds.Confirm)} to copy and finish · {Key(ShortcutIds.QuickSave)} to save · " +
               $"{Key(ShortcutIds.RegionMode)} to adjust the region · {Key(ShortcutIds.Cancel)} to cancel";
    }
}
