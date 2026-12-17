using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Snipnova.Application.Abstractions;
using Snipnova.Application.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Desktop.Controls;
using Snipnova.Desktop.Services;

namespace Snipnova.Desktop.Views;

/// <summary>
/// A screenshot pinned to the screen: a borderless, always-on-top window that can be dragged, resized by its
/// edges or the mouse wheel, and made translucent. It is an ordinary non-modal window, so everything outside
/// its bounds stays fully usable.
/// </summary>
public sealed class PinnedWindow : Window
{
    private const double EdgeSize = 7;
    private const double MinOpacity = 0.2;

    private readonly PixelBuffer _image;
    private readonly Bitmap _bitmap;
    private readonly ShortcutManager _shortcuts;
    private readonly CaptureOutputPipeline _output;
    private readonly INotificationService _notifications;
    private readonly ISettingsService _settings;
    private readonly double _aspect;

    public PinnedWindow(
        PixelBuffer image, ScreenPoint? location, ShortcutManager shortcuts, CaptureOutputPipeline output,
        INotificationService notifications, ISettingsService settings)
    {
        _image = image;
        _bitmap = image.ToBitmap();
        _shortcuts = shortcuts;
        _output = output;
        _notifications = notifications;
        _settings = settings;
        _aspect = (double)image.Width / image.Height;

        Title = "Snipnova pinned screenshot";
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = true;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        MinWidth = 32;
        MinHeight = 32;
        Icon = AppIcon.WindowIcon;

        var origin = location is { } l ? new PixelPoint(l.X, l.Y) : new PixelPoint(80, 80);
        var scaling = Screens.ScreenFromPoint(origin)?.Scaling ?? 1;
        Position = origin;
        Width = Math.Max(MinWidth, image.Width / scaling);
        Height = Math.Max(MinHeight, image.Height / scaling);

        Content = new Border
        {
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x80, 0x80, 0x80)),
            Child = new Image { Source = _bitmap, Stretch = Stretch.Fill },
        };
        ContextMenu = BuildMenu();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _bitmap.Dispose();
        _image.Dispose();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (EdgeAt(e.GetPosition(this)) is { } edge) BeginResizeDrag(edge, e);
        else BeginMoveDrag(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Cursor = EdgeAt(e.GetPosition(this)) switch
        {
            WindowEdge.West or WindowEdge.East => new Cursor(StandardCursorType.SizeWestEast),
            WindowEdge.North or WindowEdge.South => new Cursor(StandardCursorType.SizeNorthSouth),
            WindowEdge.NorthWest or WindowEdge.SouthEast => new Cursor(StandardCursorType.TopLeftCorner),
            WindowEdge.NorthEast or WindowEdge.SouthWest => new Cursor(StandardCursorType.TopRightCorner),
            _ => new Cursor(StandardCursorType.SizeAll),
        };
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y == 0) return;
        e.Handled = true;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            ChangeOpacity(e.Delta.Y > 0 ? 0.1 : -0.1);
            return;
        }

        // Zooms around the window's top-left corner and keeps the proportions of the screenshot.
        var width = Math.Clamp(Width * (e.Delta.Y > 0 ? 1.1 : 1 / 1.1), MinWidth, 8000);
        Width = width;
        Height = Math.Max(MinHeight, width / _aspect);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || HotkeyBox.ToLocalGesture(e.Key, e.KeyModifiers) is not { } gesture) return;
        ReadOnlySpan<ShortcutContext> contexts = [ShortcutContext.PinnedScreenshot];
        switch (_shortcuts.Resolve(gesture, contexts))
        {
            case ShortcutIds.PinCopy: Deliver(copy: true, saveAs: false); break;
            case ShortcutIds.PinSave: Deliver(copy: false, saveAs: false); break;
            case ShortcutIds.PinClose: Close(); break;
            case ShortcutIds.PinOpacityUp: ChangeOpacity(0.1); break;
            case ShortcutIds.PinOpacityDown: ChangeOpacity(-0.1); break;
            default: return;
        }

        e.Handled = true;
    }

    private ContextMenu BuildMenu()
    {
        MenuItem Item(string header, Action action, string? shortcutId = null)
        {
            var item = new MenuItem { Header = header };
            if (shortcutId is not null) item.Header = _shortcuts.Describe(header, shortcutId);
            item.Click += (_, _) => action();
            return item;
        }

        var opacity = new MenuItem { Header = "Opacity" };
        foreach (var percent in (int[])[100, 80, 60, 40, 20])
            opacity.Items.Add(Item($"{percent}%", () => Opacity = percent / 100.0));

        var menu = new ContextMenu();
        menu.Items.Add(Item("Copy image", () => Deliver(copy: true, saveAs: false), ShortcutIds.PinCopy));
        menu.Items.Add(Item("Save image", () => Deliver(copy: false, saveAs: false), ShortcutIds.PinSave));
        menu.Items.Add(Item("Save image as…", () => Deliver(copy: false, saveAs: true)));
        menu.Items.Add(new Separator());
        menu.Items.Add(opacity);
        menu.Items.Add(Item("Original size", ResetSize));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Close", Close, ShortcutIds.PinClose));
        return menu;
    }

    private void ResetSize()
    {
        var scaling = Screens.ScreenFromWindow(this)?.Scaling ?? 1;
        Width = Math.Max(MinWidth, _image.Width / scaling);
        Height = Math.Max(MinHeight, _image.Height / scaling);
    }

    private void ChangeOpacity(double delta) => Opacity = Math.Clamp(Math.Round(Opacity + delta, 2), MinOpacity, 1);

    private async void Deliver(bool copy, bool saveAs)
    {
        try
        {
            var result = await _output.ProcessAsync(_image, copy, !copy, _settings.Current.Output, CancellationToken.None, saveAs);
            if (!result.Succeeded && result.Errors.Count == 0) return;
            if (_settings.Current.General.ShowNotifications || !result.Succeeded)
                _notifications.Show(result.Message, result.Detail, isError: !result.Succeeded);
        }
        catch (Exception ex)
        {
            // An async void handler must not let anything escape: it would take the application down.
            _notifications.Show("Screenshot failed", ex.Message, isError: true);
        }
    }

    private WindowEdge? EdgeAt(Point p)
    {
        var west = p.X <= EdgeSize;
        var east = p.X >= Bounds.Width - EdgeSize;
        var north = p.Y <= EdgeSize;
        var south = p.Y >= Bounds.Height - EdgeSize;
        return (north, south, west, east) switch
        {
            (true, _, true, _) => WindowEdge.NorthWest,
            (true, _, _, true) => WindowEdge.NorthEast,
            (_, true, true, _) => WindowEdge.SouthWest,
            (_, true, _, true) => WindowEdge.SouthEast,
            (true, _, _, _) => WindowEdge.North,
            (_, true, _, _) => WindowEdge.South,
            (_, _, true, _) => WindowEdge.West,
            (_, _, _, true) => WindowEdge.East,
            _ => null,
        };
    }
}
