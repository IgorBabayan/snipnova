using Snipnova.Application.Capture;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Platform;
using Snipnova.Core.Settings;

namespace Snipnova.Application.Tests;

public class CaptureOutputPipelineTests
{
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeStorage _storage = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly CaptureOutputPipeline _pipeline;

    public CaptureOutputPipelineTests() =>
        _pipeline = new CaptureOutputPipeline(_clipboard, _storage, _dialogs, new FixedTime(new DateTimeOffset(2026, 12, 16, 17, 30, 45, TimeSpan.Zero)));

    private async Task<CaptureOutputResult> Run(bool copy, bool save, OutputSettings? settings = null)
    {
        using var image = PixelBuffer.Allocate(8, 6, isOpaque: true);
        return await _pipeline.ProcessAsync(image, copy, save, settings ?? new OutputSettings(), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Clipboard_only_does_not_touch_the_disk()
    {
        var result = await Run(copy: true, save: false);
        Assert.True(result.Copied);
        Assert.Null(result.SavedPath);
        Assert.Equal([(8, 6)], _clipboard.Images);
        Assert.Empty(_storage.Saved);
        Assert.Equal("Screenshot copied to clipboard", result.Message);
    }

    [Fact]
    public async Task File_only_does_not_touch_the_clipboard()
    {
        var result = await Run(copy: false, save: true);
        Assert.False(result.Copied);
        Assert.Equal("/pictures/Screenshot/auto.png", result.SavedPath);
        Assert.Empty(_clipboard.Images);
        Assert.Equal("Screenshot saved", result.Message);
        Assert.Equal(result.SavedPath, result.Detail);
    }

    [Fact]
    public async Task Both_targets_are_served()
    {
        var result = await Run(copy: true, save: true);
        Assert.True(result.Copied);
        Assert.NotNull(result.SavedPath);
        Assert.Equal("Screenshot copied and saved", result.Message);
    }

    [Fact]
    public async Task Neither_target_selected_falls_back_to_the_clipboard()
    {
        var result = await Run(copy: false, save: false);
        Assert.True(result.Copied);
    }

    [Fact]
    public async Task A_failing_save_does_not_prevent_the_copy()
    {
        _storage.Failure = new IOException("disk full");
        var result = await Run(copy: true, save: true);
        Assert.True(result.Copied);
        Assert.Null(result.SavedPath);
        Assert.Contains("disk full", Assert.Single(result.Errors));
        Assert.True(result.Succeeded);
    }

    [Fact]
    public async Task A_failing_clipboard_does_not_prevent_the_save()
    {
        _clipboard.Failure = new InvalidOperationException("clipboard busy");
        var result = await Run(copy: true, save: true);
        Assert.False(result.Copied);
        Assert.NotNull(result.SavedPath);
        Assert.Contains("clipboard busy", Assert.Single(result.Errors));
    }

    [Fact]
    public async Task Ask_where_to_save_uses_the_dialog_result_and_suggests_the_pattern_name()
    {
        _dialogs.SavePath = "/home/me/custom.jpg";
        var result = await Run(copy: false, save: true, new OutputSettings { AskWhereToSave = true, Format = ImageFormat.WebP });
        Assert.Equal("/home/me/custom.jpg", result.SavedPath);
        Assert.Equal("Screenshot_2026-12-16_17-30-45.webp", _dialogs.LastSuggestedName);
    }

    [Fact]
    public async Task Save_as_asks_for_a_path_even_when_the_settings_save_without_asking()
    {
        _dialogs.SavePath = "/home/me/picked.png";
        using var image = PixelBuffer.Allocate(8, 6, isOpaque: true);
        var result = await _pipeline.ProcessAsync(
            image, copy: false, save: true, new OutputSettings(), TestContext.Current.CancellationToken, saveAs: true);
        Assert.Equal("/home/me/picked.png", result.SavedPath);
        Assert.Equal(["/home/me/picked.png"], _storage.Saved);
        Assert.Equal("Screenshot_2026-12-16_17-30-45.png", _dialogs.LastSuggestedName);
        Assert.False(result.Copied);
    }

    [Fact]
    public async Task Saving_without_save_as_never_opens_the_dialog()
    {
        var result = await Run(copy: false, save: true);
        Assert.Null(_dialogs.LastSuggestedName);
        Assert.NotNull(result.SavedPath);
    }

    [Fact]
    public async Task Cancelling_the_save_dialog_saves_nothing_and_reports_no_error()
    {
        _dialogs.SavePath = null;
        var result = await Run(copy: false, save: true, new OutputSettings { AskWhereToSave = true });
        Assert.False(result.Succeeded);
        Assert.Empty(result.Errors);
        Assert.Empty(_storage.Saved);
    }
}

public class CaptureCoordinatorTests
{
    private static readonly MonitorInfo Left = new(0, "left", new ScreenRect(-800, 0, 800, 600), 1, false);
    private static readonly MonitorInfo Main = new(1, "main", new ScreenRect(0, 0, 1000, 700), 1, true);

    private readonly FakeScreenCapture _screen = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeClipboard _clipboard = new();
    private readonly FakeStorage _storage = new();
    // These tests cover capturing itself; the editor that follows a selection has its own tests.
    private readonly FakeSettings _settings = new() { Current = { Editor = { Enabled = false } } };
    private readonly FakeNotifications _notifications = new();
    private readonly FakeCapabilities _capabilities = new(PlatformCapabilities.ForWindows());
    private readonly FakeDialogs _dialogs = new();
    private readonly FakePins _pins = new();
    private readonly FakeShell _shell = new();
    private FakeOverlay _overlay = new(session => session.Cancel());

    private CaptureCoordinator Create() => new(
        _screen, _windows, _windows, new FakeMonitors(Left, Main), _overlay, _capabilities, _settings,
        new CaptureOutputPipeline(_clipboard, _storage, _dialogs, TimeProvider.System), _notifications, TimeProvider.System,
        new Snipnova.Infrastructure.Editing.SkiaAnnotationFlattener(), _pins, _storage, _shell, new Snipnova.Core.Editing.ApproximateTextMeasurer(), new FakeFonts());

    private static void Drag(CaptureOverlayViewModel session, ScreenPoint from, ScreenPoint to)
    {
        session.OnPointerPressed(from);
        session.OnPointerMoved(to);
        session.OnPointerReleased(to);
    }

    [Fact]
    public async Task Toolbar_trigger_opens_the_overlay_in_the_default_mode()
    {
        _settings.Current.General.DefaultMode = CaptureMode.Fullscreen;
        var result = await Create().CaptureAsync(CaptureTrigger.Toolbar, TestContext.Current.CancellationToken);
        Assert.Null(result);
        Assert.Equal(1, _overlay.Shown);
        Assert.Equal(CaptureMode.Fullscreen, _overlay.LastSession!.Mode);
        Assert.Empty(_clipboard.Images);
    }

    [Fact]
    public async Task Toolbar_trigger_uses_the_last_mode_when_remembering_is_enabled()
    {
        _settings.Current.General.RememberLastMode = true;
        _settings.Current.General.LastMode = CaptureMode.Application;
        await Create().CaptureAsync(CaptureTrigger.Toolbar, TestContext.Current.CancellationToken);
        Assert.Equal(CaptureMode.Application, _overlay.LastSession!.Mode);
    }

    [Fact]
    public async Task Rectangle_selection_is_cropped_from_the_frame_and_copied()
    {
        _overlay = new FakeOverlay(session =>
        {
            // Frame coordinates: the virtual desktop starts at x = -800, so frame x 900 is desktop x 100.
            Drag(session, new(900, 100), new(1099, 249));
            session.ConfirmCommand.Execute(null);
        });

        var result = await Create().CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);
        Assert.True(result!.Copied);
        Assert.Equal([(200, 150)], _clipboard.Images);
        Assert.Equal(("Screenshot copied to clipboard", null), _notifications.Shown.Single());
        Assert.Empty(_notifications.Errors);
    }

    [Fact]
    public async Task Notifications_can_be_turned_off()
    {
        _settings.Current.General.ShowNotifications = false;
        await Create().CaptureAsync(CaptureTrigger.Fullscreen, TestContext.Current.CancellationToken);
        Assert.Single(_clipboard.Images);
        Assert.Empty(_notifications.Shown);
    }

    [Fact]
    public async Task Fullscreen_trigger_captures_the_monitor_under_the_cursor_without_an_overlay()
    {
        _windows.Cursor = new ScreenPoint(-400, 300);
        await Create().CaptureAsync(CaptureTrigger.Fullscreen, TestContext.Current.CancellationToken);
        Assert.Equal(0, _overlay.Shown);
        Assert.Equal([(800, 600)], _clipboard.Images);
    }

    [Fact]
    public async Task Fullscreen_trigger_falls_back_to_the_primary_monitor()
    {
        _windows.Cursor = null;
        await Create().CaptureAsync(CaptureTrigger.Fullscreen, TestContext.Current.CancellationToken);
        Assert.Equal([(1000, 700)], _clipboard.Images);
    }

    [Fact]
    public async Task Active_window_trigger_captures_the_foreground_window_instantly()
    {
        _windows.Foreground = new WindowInfo(7, "Editor", "code", new ScreenRect(100, 50, 640, 480), 1);
        _windows.Windows.Add(_windows.Foreground);
        await Create().CaptureAsync(CaptureTrigger.ActiveWindow, TestContext.Current.CancellationToken);
        Assert.Equal(0, _overlay.Shown);
        Assert.Equal([(640, 480)], _clipboard.Images);
        Assert.Empty(_windows.NativeCaptures);
    }

    [Fact]
    public async Task Active_window_trigger_without_a_window_reports_instead_of_capturing()
    {
        var result = await Create().CaptureAsync(CaptureTrigger.ActiveWindow, TestContext.Current.CancellationToken);
        Assert.Null(result);
        Assert.Empty(_clipboard.Images);
        Assert.Equal(["Nothing to capture"], _notifications.Errors);
    }

    [Fact]
    public async Task Application_mode_captures_the_clicked_window_even_when_it_is_not_focused()
    {
        var front = new WindowInfo(1, "Front", "a", new ScreenRect(0, 0, 300, 300), 1);
        var back = new WindowInfo(2, "Back", "b", new ScreenRect(500, 100, 320, 240), 2);
        _windows.Windows.AddRange([front, back]);
        _windows.Foreground = front;
        _overlay = new FakeOverlay(session =>
        {
            session.OnPointerMoved(new(800 + 600, 200));
            Assert.Equal("Back", session.HoveredWindow?.Title);
            session.OnPointerPressed(new(800 + 600, 200));
        });

        await Create().CaptureAsync(CaptureTrigger.Application, TestContext.Current.CancellationToken);
        Assert.Equal([(320, 240)], _clipboard.Images);
        Assert.Empty(_windows.NativeCaptures);
        // Focus returns to the application the user came from.
        Assert.Equal([front.Handle], _windows.Activated);
    }

    [Fact]
    public async Task A_covered_window_is_captured_natively_when_the_platform_can()
    {
        var front = new WindowInfo(1, "Front", "a", new ScreenRect(0, 0, 300, 300), 1);
        var covered = new WindowInfo(2, "Covered", "b", new ScreenRect(200, 200, 400, 300), 2);
        _windows.Windows.AddRange([front, covered]);
        _windows.NativeResult = (400, 300);
        _overlay = new FakeOverlay(session =>
        {
            session.OnPointerMoved(new(800 + 550, 450));
            session.OnPointerPressed(new(800 + 550, 450));
        });

        await Create().CaptureAsync(CaptureTrigger.Application, TestContext.Current.CancellationToken);
        Assert.Equal([covered.Handle], _windows.NativeCaptures);
        Assert.Equal([(400, 300)], _clipboard.Images);
    }

    [Fact]
    public async Task A_covered_window_falls_back_to_the_visible_pixels_when_native_capture_fails()
    {
        var front = new WindowInfo(1, "Front", "a", new ScreenRect(0, 0, 300, 300), 1);
        var covered = new WindowInfo(2, "Covered", "b", new ScreenRect(200, 200, 400, 300), 2);
        _windows.Windows.AddRange([front, covered]);
        _windows.NativeResult = null;
        _overlay = new FakeOverlay(session =>
        {
            session.OnPointerMoved(new(800 + 550, 450));
            session.OnPointerPressed(new(800 + 550, 450));
        });

        await Create().CaptureAsync(CaptureTrigger.Application, TestContext.Current.CancellationToken);
        Assert.Equal([(400, 300)], _clipboard.Images);
    }

    [Fact]
    public async Task Unsupported_mode_is_reported_and_never_simulated()
    {
        _capabilities.Current = PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Gnome));
        var result = await Create().CaptureAsync(CaptureTrigger.Application, TestContext.Current.CancellationToken);
        Assert.Null(result);
        Assert.Equal(0, _screen.Calls);
        Assert.Equal(0, _overlay.Shown);
        Assert.Equal(["Capture mode unavailable"], _notifications.Errors);
    }

    [Fact]
    public async Task Toolbar_with_an_unsupported_default_mode_opens_in_rectangle_mode()
    {
        _capabilities.Current = PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Kde));
        _settings.Current.General.DefaultMode = CaptureMode.Application;
        await Create().CaptureAsync(CaptureTrigger.Toolbar, TestContext.Current.CancellationToken);
        Assert.Equal(CaptureMode.Rectangle, _overlay.LastSession!.Mode);
        Assert.False(_overlay.LastSession.CanCaptureApplication);
    }

    [Fact]
    public async Task Toolbar_toggles_decide_the_output_and_are_remembered()
    {
        _overlay = new FakeOverlay(session =>
        {
            session.SaveToFile = true;
            session.CopyToClipboard = false;
            session.SelectModeCommand.Execute(CaptureMode.Fullscreen);
            session.OnPointerMoved(new(900, 100));
            session.OnPointerPressed(new(900, 100));
        });

        var result = await Create().CaptureAsync(CaptureTrigger.Toolbar, TestContext.Current.CancellationToken);
        Assert.False(result!.Copied);
        Assert.Single(_storage.Saved);
        Assert.Empty(_clipboard.Images);
        Assert.True(_settings.Current.Output.SaveToFile);
        Assert.False(_settings.Current.Output.CopyToClipboard);
        Assert.Equal(CaptureMode.Fullscreen, _settings.Current.General.LastMode);
        Assert.Equal(1, _settings.SaveCount);
    }

    [Fact]
    public async Task A_failing_output_is_reported_as_an_error_even_with_notifications_off()
    {
        _settings.Current.General.ShowNotifications = false;
        _clipboard.Failure = new InvalidOperationException("clipboard busy");
        var result = await Create().CaptureAsync(CaptureTrigger.Fullscreen, TestContext.Current.CancellationToken);
        Assert.False(result!.Succeeded);
        Assert.Equal(["Screenshot failed"], _notifications.Errors);
        Assert.Contains("clipboard busy", _notifications.Shown.Single().Detail);
    }

    [Fact]
    public async Task Cursor_setting_is_passed_to_the_screen_capture()
    {
        _settings.Current.Capture.IncludeCursor = true;
        await Create().CaptureAsync(CaptureTrigger.Fullscreen, TestContext.Current.CancellationToken);
        Assert.True(_screen.LastIncludeCursor);
    }

    [Fact]
    public async Task A_second_trigger_while_a_capture_is_running_is_ignored()
    {
        CaptureOverlayViewModel? open = null;
        _overlay = new FakeOverlay(session => open = session);
        var coordinator = Create();

        var first = coordinator.CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);
        Assert.True(coordinator.IsBusy);
        Assert.Null(await coordinator.CaptureAsync(CaptureTrigger.Fullscreen, TestContext.Current.CancellationToken));
        Assert.Equal(1, _screen.Calls);

        open!.Cancel();
        Assert.Null(await first);
        Assert.False(coordinator.IsBusy);
    }

    [Fact]
    public async Task Copy_shortcut_copies_only_to_the_clipboard_and_keeps_the_configured_targets()
    {
        _settings.Current.Output.CopyToClipboard = false;
        _settings.Current.Output.SaveToFile = true;
        _overlay = new FakeOverlay(session =>
        {
            Drag(session, new(900, 100), new(1099, 249));
            Assert.True(session.CopySelection());
        });

        var result = await Create().CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);
        Assert.True(result!.Copied);
        Assert.Equal([(200, 150)], _clipboard.Images);
        Assert.Empty(_storage.Saved);
        // A one-off copy must not switch saving off for every later capture.
        Assert.True(_settings.Current.Output.SaveToFile);
        Assert.False(_settings.Current.Output.CopyToClipboard);
        Assert.Equal(0, _settings.SaveCount);
    }

    [Fact]
    public async Task Save_shortcut_saves_only_to_a_file_and_keeps_the_configured_targets()
    {
        _overlay = new FakeOverlay(session =>
        {
            Drag(session, new(900, 100), new(1099, 249));
            Assert.True(session.SaveSelection());
        });

        var result = await Create().CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);
        Assert.False(result!.Copied);
        Assert.Equal(["/pictures/Screenshot/auto.png"], _storage.Saved);
        Assert.Empty(_clipboard.Images);
        Assert.Null(_dialogs.LastSuggestedName);
        // A one-off save must not switch copying off for every later capture.
        Assert.True(_settings.Current.Output.CopyToClipboard);
        Assert.False(_settings.Current.Output.SaveToFile);
        Assert.Equal(0, _settings.SaveCount);
    }

    [Fact]
    public async Task Save_as_shortcut_saves_to_the_path_picked_in_the_dialog()
    {
        _dialogs.SavePath = "/home/me/picked.png";
        _overlay = new FakeOverlay(session =>
        {
            Drag(session, new(900, 100), new(1099, 249));
            Assert.True(session.SaveSelection(saveAs: true));
        });

        var result = await Create().CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);
        Assert.Equal("/home/me/picked.png", result!.SavedPath);
        Assert.Equal(["/home/me/picked.png"], _storage.Saved);
        Assert.Empty(_clipboard.Images);
        Assert.NotNull(_dialogs.LastSuggestedName);
        Assert.False(_settings.Current.Output.AskWhereToSave);
        Assert.Equal(0, _settings.SaveCount);
    }

    [Fact]
    public async Task Cancelling_the_save_as_dialog_discards_the_capture_without_an_error()
    {
        _dialogs.SavePath = null;
        _overlay = new FakeOverlay(session =>
        {
            Drag(session, new(900, 100), new(1099, 249));
            Assert.True(session.SaveSelection(saveAs: true));
        });

        var result = await Create().CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);
        Assert.False(result!.Succeeded);
        Assert.Empty(_storage.Saved);
        Assert.Empty(_clipboard.Images);
        Assert.Empty(_notifications.Shown);
    }

    [Fact]
    public async Task Settings_request_from_the_toolbar_is_forwarded()
    {
        _overlay = new FakeOverlay(session => session.OpenSettingsCommand.Execute(null));
        var coordinator = Create();
        var requested = 0;
        coordinator.SettingsRequested += () => requested++;
        Assert.Null(await coordinator.CaptureAsync(CaptureTrigger.Toolbar, TestContext.Current.CancellationToken));
        Assert.Equal(1, requested);
    }
}

public class CaptureOverlayViewModelTests
{
    private static readonly MonitorInfo[] Monitors =
    [
        new(0, "main", new ScreenRect(0, 0, 1000, 700), 1, true),
        new(1, "right", new ScreenRect(1000, 0, 800, 600), 1.5, false),
    ];

    private static CaptureOverlayViewModel Create(
        PlatformCapabilities? capabilities = null, CaptureMode mode = CaptureMode.Rectangle, WindowInfo? active = null,
        IReadOnlyList<WindowInfo>? windows = null, AppSettings? settings = null, ScreenPoint? cursor = null)
    {
        var bounds = new ScreenRect(0, 0, 1800, 700);
        var frame = new CapturedFrame(PixelBuffer.Allocate(bounds.Width, bounds.Height, isOpaque: true), bounds);
        return new CaptureOverlayViewModel(frame, Monitors, windows ?? [], active, capabilities ?? PlatformCapabilities.ForWindows(),
            settings ?? new AppSettings { Editor = { Enabled = false } }, mode, cursor);
    }

    [Fact]
    public void Starts_in_rectangle_mode_with_the_toolbar_on_the_cursor_monitor()
    {
        var session = Create(cursor: new ScreenPoint(1200, 100));
        Assert.True(session.IsRectangle);
        Assert.Equal("right", session.ToolbarMonitor.Monitor.Name);
        Assert.Equal(new ScreenRect(1000, 0, 800, 600), session.ToolbarMonitor.FrameRect);
        session.Frame.Dispose();
    }

    [Fact]
    public void Toolbar_defaults_to_the_primary_monitor_when_the_cursor_is_unknown()
    {
        var session = Create();
        Assert.Equal("main", session.ToolbarMonitor.Monitor.Name);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Drag_then_confirm_returns_the_selection()
    {
        var session = Create();
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(399, 299));
        session.OnPointerReleased(new(399, 299));
        Assert.True(session.HasSelection);
        Assert.False(session.IsCompleted);

        session.ConfirmCommand.Execute(null);
        var selection = await session.Completion;
        Assert.Equal(new CaptureSelection(CaptureMode.Rectangle, new ScreenRect(100, 100, 300, 200), null, true, false), selection);
        session.Frame.Dispose();
    }

    [Fact]
    public void Selection_can_span_several_monitors()
    {
        var session = Create();
        session.OnPointerPressed(new(900, 50));
        session.OnPointerMoved(new(1299, 349));
        session.OnPointerReleased(new(1299, 349));
        Assert.Equal(new ScreenRect(900, 50, 400, 300), session.Editor.Selection);
        session.Frame.Dispose();
    }

    [Fact]
    public void A_click_without_dragging_leaves_no_selection()
    {
        var session = Create();
        session.OnPointerPressed(new(100, 100));
        session.OnPointerReleased(new(101, 100));
        Assert.False(session.HasSelection);
        session.ConfirmCommand.Execute(null);
        Assert.False(session.IsCompleted);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Double_click_inside_the_selection_confirms_it()
    {
        var session = Create();
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(300, 300));
        session.OnPointerReleased(new(300, 300));
        session.OnDoubleClick(new(700, 600));
        Assert.False(session.IsCompleted);
        session.OnDoubleClick(new(200, 200));
        Assert.NotNull(await session.Completion);
        session.Frame.Dispose();
    }

    [Fact]
    public void Existing_selection_is_moved_and_resized_by_dragging_it()
    {
        var session = Create();
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(299, 299));
        session.OnPointerReleased(new(299, 299));

        session.OnPointerPressed(new(200, 200));          // inside: move
        session.OnPointerMoved(new(250, 230));
        session.OnPointerReleased(new(250, 230));
        Assert.Equal(new ScreenRect(150, 130, 200, 200), session.Editor.Selection);

        session.OnPointerPressed(new(350, 230));          // right edge: resize
        session.OnPointerMoved(new(400, 230));
        session.OnPointerReleased(new(400, 230));
        Assert.Equal(new ScreenRect(150, 130, 250, 200), session.Editor.Selection);
        session.Frame.Dispose();
    }

    [Fact]
    public void Arrow_keys_adjust_the_selection_and_select_all_covers_the_frame()
    {
        var session = Create();
        session.SelectAll();
        Assert.Equal(new ScreenRect(0, 0, 1800, 700), session.Editor.Selection);
        session.Adjust(-100, -100, resize: true);
        session.Adjust(10, 5, resize: false);
        Assert.Equal(new ScreenRect(10, 5, 1700, 600), session.Editor.Selection);
        session.Frame.Dispose();
    }

    [Fact]
    public void Changing_the_mode_clears_the_selection_and_updates_the_hint()
    {
        var session = Create();
        session.SelectAll();
        var redraws = 0;
        session.VisualChanged += () => redraws++;

        session.SelectModeCommand.Execute(CaptureMode.Fullscreen);
        Assert.True(session.IsFullscreen);
        Assert.False(session.HasSelection);
        Assert.Contains("display", session.Hint);
        Assert.True(redraws > 0);
        Assert.True(session.CanCaptureAllMonitors);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Fullscreen_mode_highlights_and_captures_the_monitor_under_the_pointer()
    {
        var session = Create(mode: CaptureMode.Fullscreen);
        session.OnPointerMoved(new(1500, 300));
        Assert.Equal(new ScreenRect(1000, 0, 800, 600), session.Highlight);
        session.OnPointerPressed(new(1500, 300));
        Assert.Equal(new ScreenRect(1000, 0, 800, 600), (await session.Completion)!.FrameRect);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task All_monitors_command_captures_the_whole_frame()
    {
        var session = Create(mode: CaptureMode.Fullscreen);
        session.CaptureAllMonitorsCommand.Execute(null);
        Assert.Equal(new ScreenRect(0, 0, 1800, 700), (await session.Completion)!.FrameRect);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Application_mode_highlights_the_topmost_window_and_lets_each_window_be_picked()
    {
        var dialog = new WindowInfo(1, "Find", "editor", new ScreenRect(200, 200, 200, 100), 5);
        var main = new WindowInfo(2, "Document", "editor", new ScreenRect(100, 100, 600, 400), 5);
        var session = Create(mode: CaptureMode.Application, windows: [dialog, main]);

        session.OnPointerMoved(new(250, 250));
        Assert.Same(dialog, session.HoveredWindow);
        session.OnPointerMoved(new(150, 150));
        Assert.Same(main, session.HoveredWindow);
        Assert.Equal(main.Bounds, session.Highlight);
        session.OnPointerMoved(new(900, 650));
        Assert.Null(session.HoveredWindow);
        session.OnPointerPressed(new(900, 650));
        Assert.False(session.IsCompleted);

        session.OnPointerMoved(new(150, 150));
        session.OnPointerPressed(new(150, 150));
        var selection = await session.Completion;
        Assert.Same(main, selection!.Window);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Active_window_button_captures_immediately()
    {
        var active = new WindowInfo(9, "Active", "app", new ScreenRect(50, 60, 300, 200), 1);
        var session = Create(active: active);
        session.SelectModeCommand.Execute(CaptureMode.ActiveWindow);
        var selection = await session.Completion;
        Assert.Equal((CaptureMode.ActiveWindow, new ScreenRect(50, 60, 300, 200)), (selection!.Mode, selection.FrameRect));
        Assert.Same(active, selection.Window);
        session.Frame.Dispose();
    }

    [Fact]
    public void Active_window_button_without_a_window_only_explains()
    {
        var session = Create();
        session.SelectModeCommand.Execute(CaptureMode.ActiveWindow);
        Assert.False(session.IsCompleted);
        Assert.True(session.IsRectangle);
        Assert.Contains("No active window", session.Hint);
        session.Frame.Dispose();
    }

    [Fact]
    public void Unsupported_modes_cannot_be_selected()
    {
        var wayland = PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Hyprland));
        var session = Create(wayland, mode: CaptureMode.Application);
        Assert.True(session.IsRectangle);
        Assert.False(session.CanCaptureActiveWindow);
        Assert.False(session.CanCaptureApplication);
        Assert.Contains("does not let applications", session.ApplicationToolTip);

        session.SelectModeCommand.Execute(CaptureMode.Application);
        Assert.True(session.IsRectangle);
        session.SelectModeCommand.Execute(CaptureMode.Fullscreen);
        Assert.True(session.IsFullscreen);
        session.Frame.Dispose();
    }

    [Fact]
    public void Output_toggles_never_leave_both_targets_off()
    {
        var session = Create();
        session.CopyToClipboard = false;
        Assert.True(session.SaveToFile);
        session.SaveToFile = false;
        Assert.True(session.CopyToClipboard);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Copy_shortcut_completes_the_rectangle_selection_for_the_clipboard_only()
    {
        var settings = new AppSettings();
        settings.Output.CopyToClipboard = false;
        settings.Output.SaveToFile = true;
        var session = Create(settings: settings);
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(399, 299));
        session.OnPointerReleased(new(399, 299));

        Assert.True(session.CopySelection());
        Assert.Equal(
            new CaptureSelection(CaptureMode.Rectangle, new ScreenRect(100, 100, 300, 200), null, true, false, RememberOutput: false),
            await session.Completion);
        // The toolbar toggles describe the regular capture and are left as they were.
        Assert.True(session.SaveToFile);
        Assert.False(session.CopyToClipboard);
        session.Frame.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Save_shortcuts_complete_the_rectangle_selection_for_a_file_only(bool saveAs)
    {
        var session = Create();
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(399, 299));
        session.OnPointerReleased(new(399, 299));

        Assert.True(session.SaveSelection(saveAs));
        Assert.Equal(
            new CaptureSelection(CaptureMode.Rectangle, new ScreenRect(100, 100, 300, 200), null, false, true, RememberOutput: false, SaveAs: saveAs),
            await session.Completion);
        // The toolbar toggles describe the regular capture and are left as they were.
        Assert.True(session.CopyToClipboard);
        Assert.False(session.SaveToFile);
        session.Frame.Dispose();
    }

    [Fact]
    public void Save_shortcuts_without_a_selection_only_explain()
    {
        var session = Create();
        Assert.False(session.SaveSelection());
        Assert.Contains("Ctrl+S to save it", session.Hint);
        Assert.False(session.SaveSelection(saveAs: true));
        Assert.Contains("Ctrl+Shift+S to save it", session.Hint);
        Assert.False(session.IsCompleted);

        // A selection that is still being dragged is not final yet.
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(300, 300));
        Assert.False(session.SaveSelection());
        Assert.False(session.IsCompleted);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Save_shortcut_saves_the_hovered_window_in_application_mode_and_the_display_in_fullscreen_mode()
    {
        var window = new WindowInfo(7, "Editor", "editor", new ScreenRect(200, 100, 400, 300), 1);
        var application = Create(mode: CaptureMode.Application, windows: [window]);
        Assert.False(application.SaveSelection());
        application.OnPointerMoved(new(300, 200));
        Assert.True(application.SaveSelection());
        var picked = await application.Completion;
        Assert.Equal(window, picked!.Window);
        Assert.True(picked.SaveToFile);
        Assert.False(picked.CopyToClipboard);
        application.Frame.Dispose();

        var fullscreen = Create(mode: CaptureMode.Fullscreen);
        Assert.True(fullscreen.SaveSelection(saveAs: true));
        var display = await fullscreen.Completion;
        Assert.Equal(new ScreenRect(0, 0, 1000, 700), display!.FrameRect);
        Assert.True(display.SaveAs);
        fullscreen.Frame.Dispose();
    }

    [Fact]
    public void Copy_shortcut_without_a_selection_only_explains()
    {
        var session = Create();
        Assert.False(session.CopySelection());
        Assert.False(session.IsCompleted);
        Assert.Contains("Select an area first", session.Hint);

        // A selection that is still being dragged is not final yet.
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(300, 300));
        Assert.False(session.CopySelection());
        Assert.False(session.IsCompleted);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Copy_shortcut_copies_the_hovered_window_in_application_mode()
    {
        var main = new WindowInfo(2, "Document", "editor", new ScreenRect(100, 100, 600, 400), 5);
        var session = Create(mode: CaptureMode.Application, windows: [main]);
        Assert.False(session.CopySelection());
        Assert.Contains("Point at a window", session.Hint);

        session.OnPointerMoved(new(150, 150));
        Assert.True(session.CopySelection());
        var selection = await session.Completion;
        Assert.Same(main, selection!.Window);
        Assert.Equal((main.Bounds, true, false, false),
            (selection.FrameRect, selection.CopyToClipboard, selection.SaveToFile, selection.RememberOutput));
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Copy_shortcut_copies_the_hovered_display_or_the_toolbar_display_in_fullscreen_mode()
    {
        var hovered = Create(mode: CaptureMode.Fullscreen);
        hovered.OnPointerMoved(new(1500, 300));
        Assert.True(hovered.CopySelection());
        Assert.Equal(new ScreenRect(1000, 0, 800, 600), (await hovered.Completion)!.FrameRect);
        hovered.Frame.Dispose();

        var unknown = Create(mode: CaptureMode.Fullscreen);
        Assert.True(unknown.CopySelection());
        Assert.Equal(new ScreenRect(0, 0, 1000, 700), (await unknown.Completion)!.FrameRect);
        unknown.Frame.Dispose();
    }

    [Fact]
    public void Hint_mentions_the_copy_shortcut_once_there_is_a_selection()
    {
        var session = Create();
        Assert.DoesNotContain("Ctrl+C", session.Hint);
        session.OnPointerPressed(new(100, 100));
        session.OnPointerMoved(new(300, 300));
        session.OnPointerReleased(new(300, 300));
        Assert.Contains("Ctrl+C to copy", session.Hint);
        Assert.Contains("Ctrl+S to save", session.Hint);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Cancel_completes_with_no_selection_and_settings_request_is_flagged()
    {
        var session = Create();
        session.OpenSettingsCommand.Execute(null);
        Assert.Null(await session.Completion);
        Assert.True(session.SettingsRequested);
        session.Frame.Dispose();
    }

    [Fact]
    public void A_scaled_frame_maps_monitors_proportionally()
    {
        // Wayland: monitors are reported in logical units while the portal image has twice the resolution.
        var bounds = new ScreenRect(0, 0, 1800, 700);
        using var frame = new CapturedFrame(PixelBuffer.Allocate(3600, 1400, isOpaque: true), bounds);
        var session = new CaptureOverlayViewModel(frame, Monitors, [], null, PlatformCapabilities.ForWindows(), new AppSettings(), CaptureMode.Rectangle, null);
        Assert.Equal(new ScreenRect(0, 0, 2000, 1400), session.Monitors[0].FrameRect);
        Assert.Equal(new ScreenRect(2000, 0, 1600, 1200), session.Monitors[1].FrameRect);
    }
}
