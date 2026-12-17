using Snipnova.Application.Abstractions;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Settings;
using Snipnova.Core.Storage;

namespace Snipnova.Application.Capture;

public enum CaptureTrigger
{
    /// <summary>Open the overlay with the default (or last used) mode.</summary>
    Toolbar,
    Rectangle,
    ActiveWindow,
    Application,
    Fullscreen,
}

/// <summary>Runs one capture from trigger to delivered screenshot. Only one capture can be in flight at a time.</summary>
public sealed class CaptureCoordinator(
    IScreenCaptureService screenCapture,
    IWindowCaptureService windowCapture,
    IWindowEnumerationService windows,
    IMonitorService monitors,
    ICaptureOverlayService overlay,
    IPlatformCapabilitiesService capabilities,
    ISettingsService settings,
    CaptureOutputPipeline output,
    INotificationService notifications,
    TimeProvider time,
    IAnnotationFlattener flattener,
    IPinnedScreenshotService pins,
    IScreenshotStorageService storage,
    IShellService shell,
    ITextMeasurer textMeasurer,
    IFontService fonts)
{
    private int _busy;

    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    /// <summary>Returns the delivery result, or null when the capture was cancelled, rejected or not possible.</summary>
    public async Task<CaptureOutputResult?> CaptureAsync(CaptureTrigger trigger, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return null;
        try
        {
            return await RunAsync(trigger, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            notifications.Show("Screenshot failed", ex.Message, isError: true);
            return null;
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    private async Task<CaptureOutputResult?> RunAsync(CaptureTrigger trigger, CancellationToken ct)
    {
        var current = settings.Current;
        var caps = capabilities.Current;
        var mode = trigger switch
        {
            CaptureTrigger.Rectangle => CaptureMode.Rectangle,
            CaptureTrigger.ActiveWindow => CaptureMode.ActiveWindow,
            CaptureTrigger.Application => CaptureMode.Application,
            CaptureTrigger.Fullscreen => CaptureMode.Fullscreen,
            _ => current.InitialMode,
        };

        if (caps.UnavailableReason(mode) is { } reason)
        {
            // An explicitly requested mode that cannot work is reported, never imitated.
            if (trigger != CaptureTrigger.Toolbar || !caps.ScreenCapture)
            {
                notifications.Show("Capture mode unavailable", reason, isError: true);
                return null;
            }

            mode = CaptureMode.Rectangle;
        }

        // Must be read before anything of ours takes focus.
        var activeWindow = caps.ActiveWindowDetection ? windows.GetForegroundWindow() : null;

        if (current.Capture.DelaySeconds > 0)
            await Task.Delay(TimeSpan.FromSeconds(current.Capture.DelaySeconds), time, ct);

        var monitorList = monitors.GetMonitors();
        var virtualBounds = CoordinateMapper.VirtualBounds(monitorList.Select(m => m.Bounds));
        if (virtualBounds.IsEmpty) throw new InvalidOperationException("No monitors were found.");

        IReadOnlyList<WindowInfo> windowList = caps.WindowEnumeration ? windows.GetVisibleWindows() : [];
        var cursor = windows.GetCursorPosition();

        CaptureSelection? selection;
        PixelBuffer image;
        ScreenPoint location;
        using (var frame = await screenCapture.CaptureDesktopAsync(virtualBounds, current.Capture.IncludeCursor, ct))
        {
            var instant = trigger is CaptureTrigger.ActiveWindow or CaptureTrigger.Fullscreen;
            if (instant)
            {
                selection = CreateInstantSelection(mode, frame, monitorList, activeWindow, cursor, current.Output.CopyToClipboard, current.Output.SaveToFile);
                if (selection is null)
                {
                    notifications.Show("Nothing to capture", "No active window was found.", isError: true);
                    return null;
                }
            }
            else
            {
                var session = new CaptureOverlayViewModel(
                    frame, monitorList, windowList, activeWindow, caps, current, mode, cursor, textMeasurer, () => fonts.Families)
                {
                    CopyText = text => _ = output.CopyTextAsync(text, ct),
                };
                // Export actions that keep the editor open are delivered from the frame while it is still alive.
                session.InPlaceExport = async chosen =>
                {
                    try
                    {
                        var delivered = await DeliverAsync(frame, chosen, windowList, monitorList, current, remember: false, ct);
                        session.Hint = delivered.Message;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        notifications.Show("Screenshot failed", ex.Message, isError: true);
                    }
                };

                try
                {
                    selection = await overlay.ShowAsync(session, ct);
                }
                finally
                {
                    if (activeWindow is not null) windows.Activate(activeWindow.Handle);
                }

                // Tool properties, recent colours and the like were changed in memory while editing.
                if (session.SettingsDirty) await settings.SaveAsync();
                if (session.SettingsRequested) SettingsRequested?.Invoke();
                if (selection is null) return null;
            }

            image = await ExtractAsync(frame, selection, windowList, monitorList, ct);
            location = ToVirtual(frame, selection.FrameRect);
        }

        // The frame is released by now: encoding and the clipboard only need the finished image.
        using (image) return await DeliverAsync(image, location, selection, current, remember: true, ct);
    }

    /// <summary>Renders the selection from the frame and sends it where it was asked to go.</summary>
    private async Task<CaptureOutputResult> DeliverAsync(
        CapturedFrame frame, CaptureSelection selection, IReadOnlyList<WindowInfo> windowList, IReadOnlyList<MonitorInfo> monitorList,
        AppSettings current, bool remember, CancellationToken ct)
    {
        using var image = await ExtractAsync(frame, selection, windowList, monitorList, ct);
        return await DeliverAsync(image, ToVirtual(frame, selection.FrameRect), selection, current, remember, ct);
    }

    private async Task<CaptureOutputResult> DeliverAsync(
        PixelBuffer image, ScreenPoint location, CaptureSelection selection, AppSettings current, bool remember, CancellationToken ct)
    {
        if (remember) await RememberChoicesAsync(selection);

        CaptureOutputResult result;
        if (selection.Pin)
        {
            pins.Pin(image, location);
            result = new CaptureOutputResult(false, null, [], "Screenshot pinned");
        }
        else if (selection.OpenExternal)
        {
            // The external application needs a file; it goes to the temporary folder, not into the screenshot folder.
            var name = FilenamePattern.FormatWithExtension(current.Output.FilenamePattern, time.GetLocalNow().DateTime, current.Output.Format);
            var path = await storage.SaveAsAsync(image, Path.Combine(Path.GetTempPath(), "Snipnova", name), current.Output, ct);
            shell.OpenFile(path);
            result = new CaptureOutputResult(false, null, [], "Screenshot opened");
        }
        else
        {
            result = await output.ProcessAsync(image, selection.CopyToClipboard, selection.SaveToFile, current.Output, ct, selection.SaveAs);
        }

        if (!result.Succeeded && result.Errors.Count == 0) return result;
        if (current.General.ShowNotifications || !result.Succeeded) notifications.Show(result.Message, result.Detail, isError: !result.Succeeded);
        return result;
    }

    private static ScreenPoint ToVirtual(CapturedFrame frame, ScreenRect frameRect)
    {
        var bounds = frame.VirtualBounds;
        return new ScreenPoint(
            bounds.X + (int)((long)frameRect.X * bounds.Width / frame.Pixels.Width),
            bounds.Y + (int)((long)frameRect.Y * bounds.Height / frame.Pixels.Height));
    }

    /// <summary>Raised when the user asked for the settings window from the capture toolbar.</summary>
    public event Action? SettingsRequested;

    private static CaptureSelection? CreateInstantSelection(
        CaptureMode mode, CapturedFrame frame, IReadOnlyList<MonitorInfo> monitorList, WindowInfo? activeWindow,
        ScreenPoint? cursor, bool copy, bool save)
    {
        if (mode == CaptureMode.ActiveWindow)
        {
            if (activeWindow is null) return null;
            var rect = frame.ToFrame(activeWindow.Bounds).Intersect(frame.FrameBounds);
            return rect.IsEmpty ? null : new CaptureSelection(mode, rect, activeWindow, copy, save);
        }

        var monitor = monitorList.FirstOrDefault(m => cursor is { } c && m.Bounds.Contains(c))
            ?? monitorList.FirstOrDefault(m => m.IsPrimary)
            ?? monitorList[0];
        return new CaptureSelection(mode, frame.ToFrame(monitor.Bounds).Intersect(frame.FrameBounds), null, copy, save);
    }

    private async Task<PixelBuffer> ExtractAsync(
        CapturedFrame frame, CaptureSelection selection, IReadOnlyList<WindowInfo> windowList,
        IReadOnlyList<MonitorInfo> monitorList, CancellationToken ct)
    {
        // An edited screenshot is rendered from the frozen frame: that is what the annotations were drawn on.
        if (selection.Annotations is { Count: > 0 } annotations)
            return await Task.Run(() => flattener.Flatten(frame.Pixels, selection.FrameRect, annotations), ct);

        // The desktop snapshot is exactly what the user saw, so it is preferred. Only a window that is
        // covered or partly off-screen needs the slower per-window capture.
        if (selection.Window is { } window && capabilities.Current.OccludedWindowCapture &&
            (WindowGeometry.IsOccluded(windowList, window) || WindowGeometry.IsPartlyOffscreen(window, monitorList)))
        {
            var native = await windowCapture.CaptureWindowAsync(window, ct);
            if (native is not null) return native;
        }

        var pixels = frame.Pixels;
        return selection.FrameRect == frame.FrameBounds
            ? await Task.Run(() => pixels.Crop(selection.FrameRect), ct)
            : pixels.Crop(selection.FrameRect);
    }

    private async Task RememberChoicesAsync(CaptureSelection selection)
    {
        var current = settings.Current;
        var changed = false;
        if (current.General.LastMode != selection.Mode)
        {
            current.General.LastMode = selection.Mode;
            changed = current.General.RememberLastMode;
        }

        if (selection.RememberOutput &&
            (current.Output.CopyToClipboard != selection.CopyToClipboard || current.Output.SaveToFile != selection.SaveToFile))
        {
            current.Output.CopyToClipboard = selection.CopyToClipboard;
            current.Output.SaveToFile = selection.SaveToFile;
            changed = true;
        }

        if (changed) await settings.SaveAsync();
    }
}
