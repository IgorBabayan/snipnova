using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using SkiaSharp;
using Snipnova.Application.Editing;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Settings;
using Snipnova.Desktop.Controls;
using Snipnova.Infrastructure.Editing;

namespace Snipnova.Desktop.Views;

public sealed partial class OverlayWindow : Window
{
    private readonly CaptureOverlayViewModel _session = null!;
    private readonly OverlayMonitor _monitor = null!;
    private readonly Action<nint>? _activate;
    private readonly bool _hostsToolbar;
    private ScreenshotEditorViewModel? _editor;
    private TextAnnotation? _shownDraft;
    private bool _layoutQueued;

    public OverlayWindow() => InitializeComponent();

    public OverlayWindow(
        CaptureOverlayViewModel session, OverlayMonitor monitor, Bitmap image, Func<nint, IImage?> iconProvider, Action<nint>? activate = null,
        SkiaAnnotationRenderer? renderer = null, SKImage? source = null) : this()
    {
        _session = session;
        _monitor = monitor;
        _activate = activate;
        DataContext = session;

        var bounds = monitor.Monitor.Bounds;
        var scaling = monitor.Monitor.Scaling <= 0 ? 1 : monitor.Monitor.Scaling;
        Position = new PixelPoint(bounds.X, bounds.Y);
        Width = bounds.Width / scaling;
        Height = bounds.Height / scaling;

        Surface.Image = image;
        Surface.MonitorFrameRect = monitor.FrameRect;
        Surface.IconProvider = iconProvider;
        Surface.Renderer = renderer;
        Surface.Source = source;
        Surface.Session = session;
        // Edge grab tolerance is specified in on-screen units; the editor works in frame pixels.
        session.HandleTolerance = Math.Max(session.HandleTolerance, (int)Math.Round(8 * scaling));

        _hostsToolbar = ReferenceEquals(monitor, session.ToolbarMonitor);
        ToolbarHost.IsVisible = _hostsToolbar;
        ShowActivated = _hostsToolbar;
        if (session.Settings.Appearance.ToolbarPosition == ToolbarPosition.Bottom)
        {
            ToolbarHost.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
            Toolbar.RenderTransform = TransformOperations.Parse("translateY(8px)");
        }

        if (session.Settings.Appearance.EnableAnimations) Toolbar.Classes.Add("animated");

        var editorSettings = session.Settings.Editor;
        EditorBar.Configure(editorSettings, session.Settings.Appearance.EnableAnimations);
        PropertiesPanel.Configure(editorSettings);

        // Keys are looked at before any control gets them: the shortcut manager decides by context whether a
        // key is a shortcut or belongs to the control that has the focus.
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
        session.PropertyChanged += OnSessionPropertyChanged;
        session.VisualChanged += QueueEditorLayout;
        SizeChanged += (_, _) => QueueEditorLayout();
        EditorBar.SizeChanged += (_, _) => QueueEditorLayout();
        PropertiesPanel.SizeChanged += (_, _) => QueueEditorLayout();
    }

    /// <summary>Draws the surface again after something it shows, such as a window icon, has become available.</summary>
    public void RedrawSurface() => Surface.InvalidateVisual();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        // Fullscreen keeps panels and the taskbar from drawing over the frozen desktop.
        WindowState = WindowState.FullScreen;
        Toolbar.Opacity = 1;
        Toolbar.RenderTransform = TransformOperations.Identity;
        if (ShowActivated)
        {
            // Showing a window does not make it the foreground window when the capture was started by a key the
            // system does not count as input to this process (Print Screen on Windows). The overlay would then
            // be on screen without the keyboard, and Esc would go to the application underneath.
            if (_activate is not null && TryGetPlatformHandle() is { } handle) _activate(handle.Handle);
            Activate();
            Focus();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _session.PropertyChanged -= OnSessionPropertyChanged;
        _session.VisualChanged -= QueueEditorLayout;
        if (_editor is not null) _editor.PropertyChanged -= OnEditorPropertyChanged;
    }

    private void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || HotkeyBox.ToLocalGesture(e.Key, e.KeyModifiers) is not { } gesture) return;

        // A field of the properties panel is being typed in: every key is its own, except the two that leave it.
        if (FocusManager?.GetFocusedElement() is TextBox box && !ReferenceEquals(box, TextEditor))
        {
            if (e.Key is Key.Escape or Key.Enter)
            {
                Focus();
                e.Handled = true;
            }

            return;
        }

        if (_session.HandleKey(gesture)) e.Handled = true;
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CaptureOverlayViewModel.IsEditing) || !_session.IsEditing) return;
        _editor = _session.Annotator;
        if (_editor is null) return;
        _editor.PropertyChanged += OnEditorPropertyChanged;
        // The mode toolbar has done its job once an area is selected; the editing toolbar takes over.
        ToolbarHost.IsVisible = false;
        EditorLayer.IsVisible = true;
        QueueEditorLayout();
    }

    private void OnEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ScreenshotEditorViewModel.TextDraft):
            case nameof(ScreenshotEditorViewModel.IsTextEditing):
                UpdateTextEditor();
                break;
            case nameof(ScreenshotEditorViewModel.ShowPanel):
                QueueEditorLayout();
                break;
        }
    }

    /// <summary>Coalesces layout requests: a pointer move can raise several, one layout per frame is enough.</summary>
    private void QueueEditorLayout()
    {
        if (_layoutQueued || _editor is null) return;
        _layoutQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _layoutQueued = false;
            UpdateEditorLayout();
        }, DispatcherPriority.Render);
    }

    /// <summary>Puts the toolbar and the properties panel next to the capture region, on the monitor that holds its corner.</summary>
    private void UpdateEditorLayout()
    {
        if (_editor is not { } editor || !_session.IsEditing) return;
        var hosts = ReferenceEquals(_session.EditorMonitor, _monitor);
        var showPanel = hosts && editor.ShowPanel;
        EditorBar.IsVisible = hosts;
        PropertiesPanel.IsVisible = showPanel;
        if (!hosts) return;

        EditorBar.Measure(Size.Infinity);
        PropertiesPanel.Measure(Size.Infinity);
        var bar = EditorBar.DesiredSize;
        var panel = showPanel ? PropertiesPanel.DesiredSize : default;
        var surface = Bounds.Size;

        var (x, y, w, h) = CoordinateMapper.FrameToSurface(_session.Editor.Selection, surface.Width, surface.Height, _monitor.FrameRect);
        var layout = _session.Settings.Editor.ToolbarPlacement switch
        {
            EditorToolbarPlacement.Top => ToolbarPlacement.ComputeDocked(true, bar.Width, bar.Height, panel.Width, panel.Height, surface.Width, surface.Height),
            EditorToolbarPlacement.Bottom => ToolbarPlacement.ComputeDocked(false, bar.Width, bar.Height, panel.Width, panel.Height, surface.Width, surface.Height),
            _ => ToolbarPlacement.Compute(new RectD(x, y, w, h), bar.Width, bar.Height, panel.Width, panel.Height, surface.Width, surface.Height),
        };

        Place(EditorBar, layout.ToolbarX, layout.ToolbarY);
        if (showPanel) Place(PropertiesPanel, layout.PanelX, layout.PanelY);
    }

    private static void Place(Control control, double x, double y)
    {
        x = Math.Round(x);
        y = Math.Round(y);
        if (Canvas.GetLeft(control) != x) Canvas.SetLeft(control, x);
        if (Canvas.GetTop(control) != y) Canvas.SetTop(control, y);
    }

    /// <summary>Shows the in-place text box over the text annotation that is being typed, styled like the result.</summary>
    private void UpdateTextEditor()
    {
        if (_editor is not { IsTextEditing: true, TextDraft: { } draft } || !_monitor.FrameRect.Contains(new ScreenPoint((int)draft.Position.X, (int)draft.Position.Y)))
        {
            if (!TextEditor.IsVisible) return;
            TextEditor.IsVisible = false;
            _shownDraft = null;
            Focus();
            return;
        }

        var scale = _monitor.FrameRect.Width / Bounds.Width;
        var previous = _shownDraft;
        _shownDraft = draft;

        // Typing changes the draft on every key; only what actually differs is pushed to the control.
        if (previous is null || previous.FontSize != draft.FontSize) TextEditor.FontSize = Math.Max(1, draft.FontSize / scale);
        if (previous is null || previous.FontFamily != draft.FontFamily) TextEditor.FontFamily = new FontFamily(SkiaFontService.ResolveFamily(draft.FontFamily));
        if (previous is null || previous.Bold != draft.Bold) TextEditor.FontWeight = draft.Bold ? FontWeight.Bold : FontWeight.Normal;
        if (previous is null || previous.Italic != draft.Italic) TextEditor.FontStyle = draft.Italic ? FontStyle.Italic : FontStyle.Normal;
        if (previous is null || previous.Alignment != draft.Alignment)
            TextEditor.TextAlignment = draft.Alignment switch
            {
                TextAlignmentMode.Center => TextAlignment.Center,
                TextAlignmentMode.Right => TextAlignment.Right,
                _ => TextAlignment.Left,
            };
        if (previous is null || previous.StrokeColor != draft.StrokeColor || previous.FillColor != draft.FillColor || previous.Opacity != draft.Opacity)
        {
            var text = new SolidColorBrush(Color.FromArgb(draft.StrokeColor.A, draft.StrokeColor.R, draft.StrokeColor.G, draft.StrokeColor.B), draft.Opacity);
            IBrush fill = draft.FillColor is { } f ? new SolidColorBrush(Color.FromArgb(f.A, f.R, f.G, f.B), draft.Opacity) : Brushes.Transparent;
            TextEditor.Foreground = text;
            TextEditor.CaretBrush = text;
            TextEditor.Background = fill;
            // The themed text box swaps its colours on hover and focus; these keep it looking like the annotation.
            foreach (var key in (string[])["TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused"])
                TextEditor.Resources[key] = fill;
            foreach (var key in (string[])["TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused"])
                TextEditor.Resources[key] = text;
        }

        if (previous is null)
        {
            // Same inner padding as the renderer uses, minus the border, so the committed text does not jump.
            TextEditor.Padding = new Thickness(Math.Max(0, 4 / scale - 1), Math.Max(0, 2 / scale - 1));
        }

        var (x, y, _, _) = CoordinateMapper.FrameToSurface(
            new ScreenRect((int)draft.Position.X, (int)draft.Position.Y, 1, 1), Bounds.Width, Bounds.Height, _monitor.FrameRect);
        Place(TextEditor, x, y);

        if (TextEditor.IsVisible) return;
        TextEditor.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            TextEditor.Focus();
            TextEditor.CaretIndex = TextEditor.Text?.Length ?? 0;
        }, DispatcherPriority.Input);
    }

    private void OnToggleCopy(object? sender, RoutedEventArgs e) => _session.CopyToClipboard = !_session.CopyToClipboard;

    private void OnToggleSave(object? sender, RoutedEventArgs e) => _session.SaveToFile = !_session.SaveToFile;
}
