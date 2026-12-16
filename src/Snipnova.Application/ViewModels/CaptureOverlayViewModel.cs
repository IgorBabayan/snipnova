using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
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

    public CaptureOverlayViewModel(
        CapturedFrame frame,
        IReadOnlyList<MonitorInfo> monitors,
        IReadOnlyList<WindowInfo> windows,
        WindowInfo? activeWindow,
        PlatformCapabilities capabilities,
        AppSettings settings,
        CaptureMode initialMode,
        ScreenPoint? cursor)
    {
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
        if (!_capabilities.Supports(mode)) return;
        if (mode == CaptureMode.ActiveWindow)
        {
            // Active window capture needs no further input.
            if (_activeWindow is null)
            {
                Hint = "No active window was found";
                return;
            }

            var rect = Frame.ToFrame(_activeWindow.Bounds).Intersect(Frame.FrameBounds);
            if (!rect.IsEmpty) Complete(new CaptureSelection(CaptureMode.ActiveWindow, rect, _activeWindow, CopyToClipboard, SaveToFile));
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
        if (Mode == CaptureMode.Rectangle && Editor.HasSelection)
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
    private void CaptureAllMonitors() =>
        Complete(new CaptureSelection(CaptureMode.Fullscreen, Frame.FrameBounds, null, CopyToClipboard, SaveToFile));

    [RelayCommand]
    public void Cancel() => _completion.TrySetResult(null);

    [RelayCommand]
    private void OpenSettings()
    {
        SettingsRequested = true;
        Cancel();
    }

    public void OnPointerPressed(ScreenPoint p)
    {
        SetPointer(p);
        switch (Mode)
        {
            case CaptureMode.Rectangle:
                var handle = Editor.HitTest(p, HandleTolerance);
                if (handle == SelectionHandle.None) Editor.BeginCreate(p);
                else Editor.BeginDrag(handle, p);
                break;
            case CaptureMode.Application when HoveredWindow is not null && !Highlight.IsEmpty:
                Complete(new CaptureSelection(Mode, Highlight, HoveredWindow, CopyToClipboard, SaveToFile));
                return;
            case CaptureMode.Fullscreen when !Highlight.IsEmpty:
                Complete(new CaptureSelection(Mode, Highlight, null, CopyToClipboard, SaveToFile));
                return;
        }

        VisualChanged?.Invoke();
    }

    public void OnPointerMoved(ScreenPoint p)
    {
        SetPointer(p);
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

    public void OnPointerReleased(ScreenPoint p)
    {
        if (Mode != CaptureMode.Rectangle || !Editor.IsDragging) return;
        Editor.Update(p);
        Editor.End();
        // A plain click (no drag) must not leave a one pixel selection behind.
        if (Editor.Selection.Width < 3 && Editor.Selection.Height < 3) Editor.Clear();
        HasSelection = Editor.HasSelection;
        HoverHandle = Editor.HitTest(p, HandleTolerance);
        UpdateHint();
        VisualChanged?.Invoke();
    }

    public void OnDoubleClick(ScreenPoint p)
    {
        if (Mode == CaptureMode.Rectangle && Editor.HasSelection && Editor.Selection.Contains(p)) Confirm();
    }

    public void OnPointerLeft()
    {
        if (Editor.IsDragging) return;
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
        if (Mode != CaptureMode.Rectangle) return;
        Editor.Set(Frame.FrameBounds);
        HasSelection = true;
        UpdateHint();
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

    private void UpdateHint() => Hint = Mode switch
    {
        CaptureMode.Rectangle when Editor.HasSelection => "Enter or double-click to capture · Ctrl+C to copy · Ctrl+S to save · drag to adjust · Esc to cancel",
        CaptureMode.Rectangle => "Drag to select an area · Esc to cancel",
        CaptureMode.Application => "Click a window to capture it · Esc to cancel",
        CaptureMode.Fullscreen => HasMultipleMonitors ? "Click a display to capture it · Esc to cancel" : "Click to capture the display · Esc to cancel",
        _ => "",
    };
}
