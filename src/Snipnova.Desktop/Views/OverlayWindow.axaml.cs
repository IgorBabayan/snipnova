using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Settings;

namespace Snipnova.Desktop.Views;

public sealed partial class OverlayWindow : Window
{
    private readonly CaptureOverlayViewModel _session = null!;
    private readonly Action<nint>? _activate;

    public OverlayWindow() => InitializeComponent();

    public OverlayWindow(CaptureOverlayViewModel session, OverlayMonitor monitor, Bitmap image, Func<nint, IImage?> iconProvider, Action<nint>? activate = null) : this()
    {
        _session = session;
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
        Surface.Session = session;
        // Edge grab tolerance is specified in on-screen units; the editor works in frame pixels.
        session.HandleTolerance = Math.Max(session.HandleTolerance, (int)Math.Round(8 * scaling));

        var hostsToolbar = ReferenceEquals(monitor, session.ToolbarMonitor);
        ToolbarHost.IsVisible = hostsToolbar;
        ShowActivated = hostsToolbar;
        if (session.Settings.Appearance.ToolbarPosition == ToolbarPosition.Bottom)
        {
            ToolbarHost.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom;
            Toolbar.RenderTransform = TransformOperations.Parse("translateY(8px)");
        }

        if (session.Settings.Appearance.EnableAnimations) Toolbar.Classes.Add("animated");
    }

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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        e.Handled = true;

        var step = e.KeyModifiers.HasFlag(KeyModifiers.Control) ? 10 : 1;
        var resize = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        switch (e.Key)
        {
            case Key.Escape: _session.Cancel(); break;
            case Key.Enter: _session.ConfirmCommand.Execute(null); break;
            case Key.Left: _session.Adjust(-step, 0, resize); break;
            case Key.Right: _session.Adjust(step, 0, resize); break;
            case Key.Up: _session.Adjust(0, -step, resize); break;
            case Key.Down: _session.Adjust(0, step, resize); break;
            case Key.A when e.KeyModifiers == KeyModifiers.Control: _session.SelectAll(); break;
            case Key.R: _session.SelectModeCommand.Execute(CaptureMode.Rectangle); break;
            case Key.W: _session.SelectModeCommand.Execute(CaptureMode.ActiveWindow); break;
            case Key.A: _session.SelectModeCommand.Execute(CaptureMode.Application); break;
            case Key.F: _session.SelectModeCommand.Execute(CaptureMode.Fullscreen); break;
            case Key.C when e.KeyModifiers == KeyModifiers.Control: _session.CopySelection(); break;
            case Key.C: _session.CopyToClipboard = !_session.CopyToClipboard; break;
            case Key.S when e.KeyModifiers == KeyModifiers.Control: _session.SaveSelection(); break;
            case Key.S when e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift): _session.SaveSelection(saveAs: true); break;
            case Key.S: _session.SaveToFile = !_session.SaveToFile; break;
            default: e.Handled = false; break;
        }
    }

    private void OnToggleCopy(object? sender, RoutedEventArgs e) => _session.CopyToClipboard = !_session.CopyToClipboard;

    private void OnToggleSave(object? sender, RoutedEventArgs e) => _session.SaveToFile = !_session.SaveToFile;
}
