using SkiaSharp;
using Snipnova.Application.Abstractions;
using Snipnova.Application.Capture;
using Snipnova.Application.Startup;
using Snipnova.Application.Hotkeys;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Core.Settings;
using Snipnova.Infrastructure.Imaging;
using Snipnova.Infrastructure.Ipc;
using Snipnova.Infrastructure.Settings;
using Snipnova.Infrastructure.Storage;

namespace Snipnova.Application.Tests;

public sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("snipnova-tests-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}

internal static class TestImages
{
    /// <summary>A gradient with a known pixel in the top-left corner (B=10, G=20, R=30).</summary>
    public static PixelBuffer Gradient(int width, int height, bool opaque = true)
    {
        var buffer = PixelBuffer.Allocate(width, height, opaque);
        for (var y = 0; y < height; y++)
        {
            var row = buffer.Row(y);
            for (var x = 0; x < width; x++)
            {
                row[x * 4] = (byte)(10 + x);
                row[x * 4 + 1] = (byte)(20 + y);
                row[x * 4 + 2] = 30;
                row[x * 4 + 3] = opaque ? (byte)0 : (byte)255; // opaque buffers carry garbage alpha, like a GDI capture
            }
        }

        return buffer;
    }
}

public class ImageEncoderTests
{
    private readonly SkiaImageEncoderService _encoder = new();

    [Theory]
    [InlineData(ImageFormat.Png, SKEncodedImageFormat.Png)]
    [InlineData(ImageFormat.Jpeg, SKEncodedImageFormat.Jpeg)]
    [InlineData(ImageFormat.WebP, SKEncodedImageFormat.Webp)]
    [InlineData(ImageFormat.Bmp, SKEncodedImageFormat.Bmp)]
    public void Every_format_decodes_back_at_native_resolution(ImageFormat format, SKEncodedImageFormat expected)
    {
        using var image = TestImages.Gradient(37, 23);
        using var stream = new MemoryStream();
        _encoder.Encode(image, format, 90, stream);

        stream.Position = 0;
        using var codec = SKCodec.Create(stream);
        Assert.NotNull(codec);
        Assert.Equal(expected, codec.EncodedFormat);
        Assert.Equal((37, 23), (codec.Info.Width, codec.Info.Height));
    }

    [Theory]
    [InlineData(ImageFormat.Png)]
    [InlineData(ImageFormat.Bmp)]
    public void Lossless_formats_preserve_pixels_and_ignore_garbage_alpha(ImageFormat format)
    {
        using var image = TestImages.Gradient(16, 9);
        using var stream = new MemoryStream();
        _encoder.Encode(image, format, 100, stream);

        using var decoded = SKBitmap.Decode(stream.ToArray());
        Assert.Equal(new SKColor(30, 20, 10, 255), decoded.GetPixel(0, 0));
        Assert.Equal(new SKColor(30, 28, 25, 255), decoded.GetPixel(15, 8));
    }

    [Fact]
    public void Png_keeps_transparency_when_the_image_has_alpha()
    {
        using var image = PixelBuffer.Allocate(2, 1, isOpaque: false);
        image.Row(0).Clear();
        image.Row(0)[4] = image.Row(0)[5] = image.Row(0)[6] = image.Row(0)[7] = 255;
        using var stream = new MemoryStream();
        _encoder.Encode(image, ImageFormat.Png, 100, stream);

        using var decoded = SKBitmap.Decode(stream.ToArray());
        Assert.Equal(0, decoded.GetPixel(0, 0).Alpha);
        Assert.Equal(255, decoded.GetPixel(1, 0).Alpha);
    }

    [Fact]
    public void Lower_quality_produces_smaller_lossy_files()
    {
        using var image = TestImages.Gradient(200, 200);
        using var high = new MemoryStream();
        using var low = new MemoryStream();
        _encoder.Encode(image, ImageFormat.Jpeg, 95, high);
        _encoder.Encode(image, ImageFormat.Jpeg, 10, low);
        Assert.True(low.Length < high.Length);
    }

    [Fact]
    public void Decoder_round_trips_a_saved_png()
    {
        using var temp = new TempDirectory();
        using var image = TestImages.Gradient(12, 7);
        var path = Path.Combine(temp.Path, "frame.png");
        using (var file = File.Create(path)) _encoder.Encode(image, ImageFormat.Png, 100, file);

        using var decoded = SkiaImageDecoder.DecodeFile(path);
        Assert.Equal((12, 7, true), (decoded.Width, decoded.Height, decoded.IsOpaque));
        Assert.Equal([(byte)10, (byte)20, (byte)30], decoded.Row(0)[..3].ToArray());
    }
}

public class ScreenshotStorageTests : IDisposable
{
    private static readonly DateTime Timestamp = new(2026, 12, 16, 17, 30, 45);
    private readonly TempDirectory _temp = new();
    private readonly ScreenshotStorageService _storage;

    public ScreenshotStorageTests() => _storage = new ScreenshotStorageService(new SkiaImageEncoderService(), () => _temp.Path);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Default_directory_is_the_Screenshot_folder_inside_pictures() =>
        Assert.Equal(Path.Combine(_temp.Path, "Screenshot"), _storage.ResolveDirectory(new OutputSettings()));

    [Fact]
    public void A_configured_directory_wins()
    {
        var settings = new OutputSettings { Directory = "/custom/place" };
        Assert.Equal("/custom/place", _storage.ResolveDirectory(settings));
        Assert.Equal("/custom/place", CreateWithSystemFolder(Path.Combine(_temp.Path, "Screenshots")).ResolveDirectory(settings));
    }

    [Fact]
    public async Task The_system_screenshot_folder_is_the_default_where_there_is_one()
    {
        var folder = Path.Combine(_temp.Path, "OneDrive", "Screenshots");
        var storage = CreateWithSystemFolder(folder);
        Assert.Equal(folder, storage.ResolveDirectory(new OutputSettings()));

        using var image = TestImages.Gradient(4, 4);
        var path = await storage.SaveAsync(image, new OutputSettings(), Timestamp, TestContext.Current.CancellationToken);
        Assert.Equal(folder, Path.GetDirectoryName(path));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void An_unknown_system_screenshot_folder_falls_back_to_pictures() =>
        Assert.Equal(Path.Combine(_temp.Path, "Screenshot"), CreateWithSystemFolder(null).ResolveDirectory(new OutputSettings()));

    [Fact]
    public void Windows_reports_its_screenshot_folder()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Known folders only exist on Windows.");
            return;
        }

        var folder = new Snipnova.Platform.Windows.WindowsScreenshotFolder().Resolve();
        Assert.True(Path.IsPathFullyQualified(folder!), folder);
    }

    private ScreenshotStorageService CreateWithSystemFolder(string? folder) =>
        new(new SkiaImageEncoderService(), () => _temp.Path, new FakeSystemScreenshotFolder(folder));

    private sealed class FakeSystemScreenshotFolder(string? folder) : ISystemScreenshotFolder
    {
        public string? Resolve() => folder;
    }

    [Fact]
    public async Task Saving_creates_the_directory_and_uses_the_pattern()
    {
        using var image = TestImages.Gradient(20, 10);
        var path = await _storage.SaveAsync(image, new OutputSettings(), Timestamp, TestContext.Current.CancellationToken);
        Assert.Equal(Path.Combine(_temp.Path, "Screenshot", "Screenshot_2026-12-16_17-30-45.png"), path);
        using var decoded = SKBitmap.Decode(path);
        Assert.Equal((20, 10), (decoded.Width, decoded.Height));
    }

    [Fact]
    public async Task Existing_screenshots_are_never_overwritten()
    {
        using var image = TestImages.Gradient(4, 4);
        var settings = new OutputSettings();
        var ct = TestContext.Current.CancellationToken;
        var first = await _storage.SaveAsync(image, settings, Timestamp, ct);
        var original = await File.ReadAllBytesAsync(first, ct);

        using var other = TestImages.Gradient(9, 9);
        var second = await _storage.SaveAsync(other, settings, Timestamp, ct);
        var third = await _storage.SaveAsync(other, settings, Timestamp, ct);

        Assert.Equal("Screenshot_2026-12-16_17-30-45 (2).png", Path.GetFileName(second));
        Assert.Equal("Screenshot_2026-12-16_17-30-45 (3).png", Path.GetFileName(third));
        Assert.Equal(original, await File.ReadAllBytesAsync(first, ct));
    }

    [Fact]
    public async Task Concurrent_saves_with_the_same_name_all_survive()
    {
        using var image = TestImages.Gradient(4, 4);
        var settings = new OutputSettings();
        var paths = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => _storage.SaveAsync(image, settings, Timestamp, TestContext.Current.CancellationToken)));
        Assert.Equal(8, paths.Distinct().Count());
        Assert.All(paths, p => Assert.True(File.Exists(p)));
    }

    [Theory]
    [InlineData(ImageFormat.Jpeg, ".jpg")]
    [InlineData(ImageFormat.WebP, ".webp")]
    [InlineData(ImageFormat.Bmp, ".bmp")]
    public async Task The_configured_format_decides_extension_and_content(ImageFormat format, string extension)
    {
        using var image = TestImages.Gradient(10, 10);
        var path = await _storage.SaveAsync(image, new OutputSettings { Format = format, Quality = 80 }, Timestamp, TestContext.Current.CancellationToken);
        Assert.Equal(extension, Path.GetExtension(path));
        using var codec = SKCodec.Create(path);
        Assert.Equal(format.ToString(), codec.EncodedFormat.ToString(), ignoreCase: true);
    }

    [Fact]
    public async Task Save_as_follows_the_chosen_extension_and_adds_one_when_missing()
    {
        using var image = TestImages.Gradient(10, 10);
        var ct = TestContext.Current.CancellationToken;
        var settings = new OutputSettings { Format = ImageFormat.Png };

        var jpeg = await _storage.SaveAsAsync(image, Path.Combine(_temp.Path, "sub", "picked.jpg"), settings, ct);
        using (var codec = SKCodec.Create(jpeg)) Assert.Equal(SKEncodedImageFormat.Jpeg, codec.EncodedFormat);

        var bare = await _storage.SaveAsAsync(image, Path.Combine(_temp.Path, "noext"), settings, ct);
        Assert.Equal(".png", Path.GetExtension(bare));
        Assert.True(File.Exists(bare));
    }
}

public class SettingsPersistenceTests
{
    [Fact]
    public void Round_trip_preserves_every_section()
    {
        var settings = new AppSettings
        {
            General = { LaunchOnStartup = true, StartMinimized = false, RememberLastMode = true, DefaultMode = CaptureMode.Application, LastMode = CaptureMode.Fullscreen },
            Shortcuts = { OpenToolbar = "Ctrl+Shift+S", Fullscreen = "Alt+F11" },
            Output = { CopyToClipboard = false, SaveToFile = true, Directory = "/data/shots", Format = ImageFormat.WebP, Quality = 55, FilenamePattern = "cap_HH-mm", AskWhereToSave = true },
            Capture = { IncludeCursor = true, ShowCrosshair = false, OverlayOpacity = 0.6, EnableMagnifier = false, DelaySeconds = 5 },
            Appearance = { Theme = ThemePreference.Dark, AccentColor = "#22A06B", EnableAnimations = false, ToolbarPosition = ToolbarPosition.Bottom },
        };

        var json = SettingsSerializer.Serialize(settings);
        var restored = SettingsSerializer.Deserialize(json);
        Assert.Equal(json, SettingsSerializer.Serialize(restored));
        Assert.Equal(ImageFormat.WebP, restored.Output.Format);
        Assert.Equal(ToolbarPosition.Bottom, restored.Appearance.ToolbarPosition);
    }

    [Fact]
    public void Json_is_human_readable()
    {
        var json = SettingsSerializer.Serialize(new AppSettings { Shortcuts = { OpenToolbar = "Ctrl+Shift+S" } });
        Assert.Contains("\"openToolbar\": \"Ctrl+Shift+S\"", json);
        Assert.Contains("\"format\": \"Png\"", json);
        Assert.Contains("\"defaultMode\": \"Rectangle\"", json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("[1,2,3]")]
    [InlineData("null")]
    public void Unreadable_content_yields_defaults(string? json)
    {
        var settings = SettingsSerializer.Deserialize(json);
        Assert.Equal("PrintScreen", settings.Shortcuts.OpenToolbar);
        Assert.True(settings.Output.CopyToClipboard);
    }

    [Fact]
    public void Settings_saved_before_the_mode_shortcuts_had_defaults_take_them_once()
    {
        var old = SettingsSerializer.Deserialize("""
            {
              "schemaVersion": 1,
              "shortcuts": { "openToolbar": "PrintScreen", "rectangle": "", "activeWindow": "Ctrl+Alt+W", "application": "", "fullscreen": "" }
            }
            """);
        Assert.Equal(AppSettings.CurrentSchemaVersion, old.SchemaVersion);
        Assert.Equal("Shift+PrintScreen", old.Shortcuts.Rectangle);
        Assert.Equal("Ctrl+Alt+W", old.Shortcuts.ActiveWindow);
        Assert.Equal("Ctrl+PrintScreen", old.Shortcuts.Application);
        Assert.Equal("Ctrl+Shift+PrintScreen", old.Shortcuts.Fullscreen);

        // Once on the current version, a shortcut the user cleared stays cleared.
        old.Shortcuts.Rectangle = "";
        var reloaded = SettingsSerializer.Deserialize(SettingsSerializer.Serialize(old));
        Assert.Equal("", reloaded.Shortcuts.Rectangle);
        Assert.Equal("Ctrl+PrintScreen", reloaded.Shortcuts.Application);
    }

    [Fact]
    public void Partial_and_hand_edited_files_are_completed_and_repaired()
    {
        var settings = SettingsSerializer.Deserialize("""
            {
              // comments and trailing commas are tolerated
              "output": { "quality": 500, "format": "Jpeg", },
              "capture": null,
              "futureOption": true
            }
            """);
        Assert.Equal(ImageFormat.Jpeg, settings.Output.Format);
        Assert.Equal(100, settings.Output.Quality);
        Assert.NotNull(settings.Capture);
        Assert.Equal("PrintScreen", settings.Shortcuts.OpenToolbar);
    }

    [Fact]
    public async Task A_missing_settings_file_is_reported_as_a_first_run()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "settings.json");

        var first = new JsonSettingsService(path);
        first.Load();
        Assert.False(first.HasExistingSettings);

        // Saving the defaults ends the first run, for this instance and for the next one.
        await first.SaveAsync();
        Assert.True(first.HasExistingSettings);

        var second = new JsonSettingsService(path);
        second.Load();
        Assert.True(second.HasExistingSettings);
    }

    [Fact]
    public async Task Service_persists_between_instances_and_raises_changed()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "nested", "settings.json");

        var first = new JsonSettingsService(path);
        first.Load();
        var raised = 0;
        first.Changed += _ => raised++;
        first.Current.Output.Format = ImageFormat.Bmp;
        first.Current.Capture.DelaySeconds = 10;
        await first.SaveAsync();
        Assert.Equal(1, raised);

        var second = new JsonSettingsService(path);
        second.Load();
        Assert.Equal(ImageFormat.Bmp, second.Current.Output.Format);
        Assert.Equal(10, second.Current.Capture.DelaySeconds);
        Assert.False(File.Exists(path + ".tmp"));
    }
}

public class HotkeyManagerTests
{
    private readonly FakeHotkeys _service = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeCapabilities _capabilities = new(PlatformCapabilities.ForWindows());

    private readonly FakeSystemOverride _systemOverride = new();

    private HotkeyManager Create() => new(_service, _settings, _capabilities, _systemOverride);

    [Fact]
    public void Default_settings_register_a_shortcut_for_the_toolbar_and_every_capture_mode()
    {
        using var manager = Create();
        manager.Apply();
        Assert.Equal(HotkeyGesture.Parse("PrintScreen"), _service.Registered[nameof(CaptureTrigger.Toolbar)]);
        Assert.Equal(HotkeyGesture.Parse("Shift+PrintScreen"), _service.Registered[nameof(CaptureTrigger.Rectangle)]);
        Assert.Equal(HotkeyGesture.Parse("Alt+PrintScreen"), _service.Registered[nameof(CaptureTrigger.ActiveWindow)]);
        Assert.Equal(HotkeyGesture.Parse("Ctrl+PrintScreen"), _service.Registered[nameof(CaptureTrigger.Application)]);
        Assert.Equal(HotkeyGesture.Parse("Ctrl+Shift+PrintScreen"), _service.Registered[nameof(CaptureTrigger.Fullscreen)]);
        Assert.Equal(5, _service.Registered.Count);
        Assert.All(manager.Bindings, b => Assert.Equal(HotkeyBindingState.Active, b.State));
    }

    [Fact]
    public void Cleared_shortcuts_stay_unassigned()
    {
        _settings.Current.Shortcuts = new ShortcutSettings { Rectangle = "", ActiveWindow = "", Application = "", Fullscreen = "" };
        using var manager = Create();
        manager.Apply();
        Assert.Single(_service.Registered);
        Assert.All(manager.Bindings.Skip(1), b => Assert.Equal(HotkeyBindingState.Unassigned, b.State));
    }

    [Theory]
    [InlineData(CaptureTrigger.Rectangle)]
    [InlineData(CaptureTrigger.ActiveWindow)]
    [InlineData(CaptureTrigger.Application)]
    [InlineData(CaptureTrigger.Fullscreen)]
    public void Each_default_mode_shortcut_raises_its_own_trigger(CaptureTrigger trigger)
    {
        using var manager = Create();
        manager.Apply();
        var received = new List<CaptureTrigger>();
        manager.Triggered += received.Add;
        _service.Press(trigger.ToString());
        Assert.Equal([trigger], received);
    }

    [Fact]
    public void Duplicate_and_invalid_shortcuts_are_detected_without_registering_them()
    {
        var bindings = HotkeyManager.Validate(new ShortcutSettings { OpenToolbar = "Ctrl+Shift+S", Rectangle = "shift+ctrl+s", Fullscreen = "Banana" });
        Assert.Equal(HotkeyBindingState.Active, bindings.Single(b => b.Trigger == CaptureTrigger.Toolbar).State);
        var duplicate = bindings.Single(b => b.Trigger == CaptureTrigger.Rectangle);
        Assert.Equal(HotkeyBindingState.Duplicate, duplicate.State);
        Assert.Contains("Open capture toolbar", duplicate.Message);
        Assert.Equal(HotkeyBindingState.Invalid, bindings.Single(b => b.Trigger == CaptureTrigger.Fullscreen).State);
    }

    [Fact]
    public void A_shortcut_taken_by_the_system_is_reported_with_instructions()
    {
        _service.Taken.Add(HotkeyGesture.Parse("PrintScreen"));
        using var manager = Create();
        manager.Apply();
        var binding = manager.Bindings[0];
        Assert.Equal(HotkeyBindingState.Conflict, binding.State);
        Assert.Contains("already used", binding.Message);
        Assert.Contains("Snipping Tool", binding.Message);
        // The other default shortcuts are separate key combinations and keep working.
        Assert.DoesNotContain(nameof(CaptureTrigger.Toolbar), _service.Registered.Keys);
        Assert.Equal(4, _service.Registered.Count);
    }

    [Fact]
    public void Platforms_without_global_shortcuts_get_guidance_instead_of_a_registration()
    {
        _capabilities.Current = PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Hyprland));
        using var manager = Create();
        manager.Apply();
        Assert.Equal(HotkeyBindingState.Unsupported, manager.Bindings[0].State);
        Assert.Contains("hyprland.conf", manager.Bindings[0].Message);
        Assert.Empty(_service.Registered);
    }

    [Fact]
    public void A_shortcut_the_system_takes_for_itself_is_a_conflict_even_though_it_registered()
    {
        // Windows 11 opens Snipping Tool on Print Screen: RegisterHotKey succeeds but the key never arrives.
        var manager = new HotkeyManager(_service, _settings, _capabilities, new FakeSystemOverride("PrintScreen"));
        using var _ = manager;
        manager.Apply();

        var binding = manager.Bindings[0];
        Assert.Equal(HotkeyBindingState.Conflict, binding.State);
        Assert.Equal("The system is using this shortcut.", binding.Message);
        Assert.NotNull(HotkeyManager.DescribeProblems(manager.Bindings));
    }

    [Fact]
    public void Another_shortcut_is_unaffected_by_the_system_override()
    {
        _settings.Current.Shortcuts.OpenToolbar = "Ctrl+Shift+S";
        var manager = new HotkeyManager(_service, _settings, _capabilities, new FakeSystemOverride("PrintScreen"));
        using var _ = manager;
        manager.Apply();

        Assert.Equal(HotkeyBindingState.Active, manager.Bindings[0].State);
        Assert.Null(HotkeyManager.DescribeProblems(manager.Bindings));
    }

    [Fact]
    public void What_the_platform_reported_is_kept_in_the_message()
    {
        _service.Taken.Add(HotkeyGesture.Parse("PrintScreen"));
        using var manager = Create();
        manager.Apply();
        Assert.Contains("taken by another application", manager.Bindings[0].Message);
    }

    [Fact]
    public void A_shortcut_that_arrives_is_recorded()
    {
        using var manager = Create();
        manager.Apply();
        Assert.Null(manager.LastReceived);

        var observed = 0;
        manager.Received += () => observed++;
        _service.Press(nameof(CaptureTrigger.Toolbar));

        Assert.Equal(1, observed);
        Assert.Equal("Open capture toolbar", manager.LastReceived!.Value.Label);
    }

    [Fact]
    public void Pressing_a_registered_shortcut_raises_the_matching_trigger()
    {
        _settings.Current.Shortcuts.Fullscreen = "Ctrl+F12";
        using var manager = Create();
        manager.Apply();
        var triggers = new List<CaptureTrigger>();
        manager.Triggered += triggers.Add;
        _service.Press(nameof(CaptureTrigger.Fullscreen));
        _service.Press(nameof(CaptureTrigger.Toolbar));
        Assert.Equal([CaptureTrigger.Fullscreen, CaptureTrigger.Toolbar], triggers);
    }

    [Fact]
    public async Task Shortcuts_are_reapplied_only_when_they_change()
    {
        using var manager = Create();
        manager.Apply();
        var before = _service.UnregisterCalls;

        _settings.Current.Output.Quality = 50;
        await _settings.SaveAsync();
        Assert.Equal(before, _service.UnregisterCalls);

        _settings.Current.Shortcuts.OpenToolbar = "Ctrl+Alt+P";
        await _settings.SaveAsync();
        Assert.Equal(before + 1, _service.UnregisterCalls);
        Assert.Equal(HotkeyGesture.Parse("Ctrl+Alt+P"), _service.Registered[nameof(CaptureTrigger.Toolbar)]);
    }
}

public class StartupPolicyTests
{
    [Fact]
    public void The_first_run_ever_always_opens_the_window()
    {
        // Nothing else would be visible: the shortcut may be taken and the desktop may have no tray.
        Assert.True(StartupPolicy.ShouldShowSettings(isFirstLaunch: true, hasExistingSettings: false, startMinimized: true));
        Assert.True(StartupPolicy.ShouldShowSettings(isFirstLaunch: true, hasExistingSettings: false, startMinimized: false));
    }

    [Fact]
    public void Later_runs_respect_start_minimized()
    {
        Assert.False(StartupPolicy.ShouldShowSettings(isFirstLaunch: true, hasExistingSettings: true, startMinimized: true));
        Assert.True(StartupPolicy.ShouldShowSettings(isFirstLaunch: true, hasExistingSettings: true, startMinimized: false));
    }

    [Fact]
    public void A_second_launch_always_opens_the_window()
    {
        Assert.True(StartupPolicy.ShouldShowSettings(isFirstLaunch: false, hasExistingSettings: true, startMinimized: true));
    }
}

public class HotkeyProblemReportTests
{
    private static HotkeyBinding Binding(CaptureTrigger trigger, string label, string gesture, HotkeyBindingState state, string message = "") =>
        new(trigger, label, gesture, state, message);

    [Fact]
    public void Working_and_unassigned_shortcuts_are_not_a_problem()
    {
        Assert.Null(HotkeyManager.DescribeProblems([
            Binding(CaptureTrigger.Toolbar, "Open capture toolbar", "PrintScreen", HotkeyBindingState.Active),
            Binding(CaptureTrigger.Fullscreen, "Capture fullscreen", "", HotkeyBindingState.Unassigned),
        ]));
        Assert.Null(HotkeyManager.DescribeProblems([]));
    }

    [Fact]
    public void A_single_conflict_names_the_shortcut_and_keeps_its_guidance()
    {
        var report = HotkeyManager.DescribeProblems([
            Binding(CaptureTrigger.Toolbar, "Open capture toolbar", "PrintScreen", HotkeyBindingState.Conflict, "PrintScreen is already used by the system."),
        ]);
        Assert.NotNull(report);
        Assert.Contains("Open capture toolbar", report.Message);
        Assert.Equal("PrintScreen is already used by the system.", report.Detail);
    }

    [Fact]
    public void Several_problems_are_counted()
    {
        var report = HotkeyManager.DescribeProblems([
            Binding(CaptureTrigger.Toolbar, "Open capture toolbar", "PrintScreen", HotkeyBindingState.Conflict, "taken"),
            Binding(CaptureTrigger.Rectangle, "Capture rectangle", "Banana", HotkeyBindingState.Invalid, "not valid"),
        ]);
        Assert.Equal("2 shortcuts are not working", report!.Message);
        Assert.Equal("taken", report.Detail);
    }

    [Fact]
    public void A_problem_without_a_message_still_says_something_useful()
    {
        var report = HotkeyManager.DescribeProblems([
            Binding(CaptureTrigger.Toolbar, "Open capture toolbar", "Ctrl+P", HotkeyBindingState.Unsupported),
        ]);
        Assert.Contains("Ctrl+P", report!.Detail);
    }

    [Fact]
    public void Wayland_reports_its_own_shortcut_as_unsupported_with_the_command_to_bind()
    {
        var settings = new ShortcutSettings();
        var capabilities = PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Hyprland));
        var bindings = HotkeyManager.Validate(settings)
            .Select(b => b.State == HotkeyBindingState.Active
                ? b with { State = HotkeyBindingState.Unsupported, Message = capabilities.HotkeyGuidance }
                : b)
            .ToArray();

        var report = HotkeyManager.DescribeProblems(bindings);
        Assert.Contains("snipnova --capture rectangle", report!.Detail);
    }
}

public class SettingsViewModelTests
{
    private readonly FakeSettings _settings = new();
    private readonly FakeAutoStart _autoStart = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeShell _shell = new();
    private readonly FakeStorage _storage = new();
    private readonly FakeHotkeys _hotkeys = new();
    private FakeSystemOverride _systemOverride = new();

    private SettingsViewModel Create(PlatformCapabilities? capabilities = null)
    {
        var caps = new FakeCapabilities(capabilities ?? PlatformCapabilities.ForWindows());
        var manager = new HotkeyManager(_hotkeys, _settings, caps, _systemOverride);
        manager.Apply();
        return new SettingsViewModel(_settings, caps, _autoStart, _dialogs, _shell, _storage, manager, _systemOverride);
    }

    [Fact]
    public void Loading_does_not_write_settings()
    {
        using var vm = Create();
        Assert.Equal(0, _settings.SaveCount);
        Assert.Equal("/pictures/Screenshot", vm.Directory);
        Assert.Equal(8, vm.Sections.Length);
    }

    [Fact]
    public void Editing_a_value_stores_and_saves_it()
    {
        using var vm = Create();
        vm.Format = ImageFormat.Jpeg;
        vm.Quality = 70;
        vm.DelaySeconds = 3;
        vm.Theme = ThemePreference.Dark;
        Assert.Equal(ImageFormat.Jpeg, _settings.Current.Output.Format);
        Assert.Equal(70, _settings.Current.Output.Quality);
        Assert.Equal(3, _settings.Current.Capture.DelaySeconds);
        Assert.Equal(ThemePreference.Dark, _settings.Current.Appearance.Theme);
        Assert.Equal(4, _settings.SaveCount);
        Assert.True(vm.IsLossyFormat);
        Assert.EndsWith(".jpg", vm.FilenamePreview);
    }

    [Fact]
    public void The_default_directory_stays_symbolic_and_a_custom_one_is_stored()
    {
        using var vm = Create();
        vm.ShowDimensions = false;
        Assert.Null(_settings.Current.Output.Directory);

        _dialogs.Folder = "/mnt/shots";
        vm.BrowseDirectoryCommand.Execute(null);
        Assert.Equal("/mnt/shots", _settings.Current.Output.Directory);

        vm.ResetDirectoryCommand.Execute(null);
        Assert.Null(_settings.Current.Output.Directory);
        Assert.Equal("/pictures/Screenshot", vm.Directory);
    }

    [Fact]
    public void Output_switches_cannot_both_be_off()
    {
        using var vm = Create();
        vm.CopyToClipboard = false;
        Assert.True(vm.SaveToFile);
        Assert.True(_settings.Current.Output.SaveToFile);
        vm.SaveToFile = false;
        Assert.True(vm.CopyToClipboard);
    }

    [Fact]
    public void Launch_on_startup_drives_the_platform_autostart()
    {
        using var vm = Create();
        vm.LaunchOnStartup = true;
        Assert.True(_autoStart.Enabled);
        vm.LaunchOnStartup = false;
        Assert.False(_autoStart.Enabled);
    }

    [Fact]
    public void Changing_a_shortcut_reregisters_it_and_surfaces_conflicts()
    {
        _hotkeys.Taken.Add(HotkeyGesture.Parse("Ctrl+Shift+X"));
        using var vm = Create();
        var toolbar = vm.Shortcuts[0];

        toolbar.Gesture = "Ctrl+Shift+X";
        Assert.Equal("Ctrl+Shift+X", _settings.Current.Shortcuts.OpenToolbar);
        Assert.True(toolbar.HasProblem);
        Assert.Contains("already used", toolbar.Message);

        toolbar.Gesture = "Ctrl+Shift+Y";
        Assert.False(toolbar.HasProblem);
        Assert.Equal(HotkeyGesture.Parse("Ctrl+Shift+Y"), _hotkeys.Registered[nameof(CaptureTrigger.Toolbar)]);

        toolbar.ClearCommand.Execute(null);
        Assert.Equal("", _settings.Current.Shortcuts.OpenToolbar);
        Assert.DoesNotContain(nameof(CaptureTrigger.Toolbar), _hotkeys.Registered.Keys);
    }

    [Fact]
    public void Only_supported_capture_modes_are_offered()
    {
        using var vm = Create(PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Gnome)));
        Assert.Equal([CaptureMode.Rectangle, CaptureMode.Fullscreen], vm.CaptureModes);
        Assert.False(vm.HotkeysSupported);
        Assert.False(vm.CanIncludeCursor);
        Assert.True(vm.HasCaptureGuidance);
    }

    [Fact]
    public void A_system_shortcut_override_is_offered_for_repair_and_clears_the_conflict()
    {
        _systemOverride = new FakeSystemOverride("PrintScreen");
        using var vm = Create();
        Assert.True(vm.HasSystemOverride);
        Assert.True(vm.Shortcuts[0].HasProblem);

        vm.FixSystemOverrideCommand.Execute(null);
        Assert.Equal(1, _systemOverride.DisableCalls);
        Assert.False(vm.HasSystemOverride);
        Assert.Contains("Done", vm.SystemOverrideStatus);
        Assert.False(vm.Shortcuts[0].HasProblem);
    }

    [Fact]
    public void A_system_override_that_cannot_be_changed_says_so_and_keeps_the_offer()
    {
        _systemOverride = new FakeSystemOverride("PrintScreen") { CanDisable = false };
        using var vm = Create();

        vm.FixSystemOverrideCommand.Execute(null);
        Assert.True(vm.HasSystemOverride);
        Assert.Contains("could not be changed", vm.SystemOverrideStatus);
    }

    [Fact]
    public void Diagnostics_say_what_the_session_can_do_and_what_has_arrived()
    {
        using var vm = Create();
        Assert.Contains("Windows", vm.ShortcutDiagnostics);
        Assert.Contains("global shortcuts supported", vm.ShortcutDiagnostics);
        Assert.Contains("No shortcut has reached Snipnova yet", vm.LastReceived);

        _hotkeys.Press(nameof(CaptureTrigger.Toolbar));
        Assert.Contains("Open capture toolbar", vm.LastReceived);
    }

    [Fact]
    public void Showing_state_never_writes_settings()
    {
        using var vm = Create();
        var before = _settings.SaveCount;
        _hotkeys.Press(nameof(CaptureTrigger.Toolbar));
        vm.SelectedSection = 1;
        Assert.Equal(before, _settings.SaveCount);
    }

    [Fact]
    public void Diagnostics_name_a_session_without_global_shortcuts()
    {
        using var vm = Create(PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Kde)));
        Assert.Contains("global shortcuts not available", vm.ShortcutDiagnostics);
    }

    [Fact]
    public void The_repair_is_offered_even_when_the_system_setting_looks_clear()
    {
        // The setting may simply not be recorded, so a configured Print Screen always gets the offer.
        _systemOverride = new FakeSystemOverride(repairable: "PrintScreen");
        using var vm = Create();
        Assert.False(vm.HasSystemOverride);
        Assert.True(vm.CanRepairShortcut);
        Assert.Contains("PrintScreen", vm.RepairOffer);
    }

    [Fact]
    public void The_repair_is_not_offered_for_a_shortcut_the_user_does_not_use()
    {
        _settings.Current.Shortcuts.OpenToolbar = "Ctrl+Shift+F9";
        _systemOverride = new FakeSystemOverride(repairable: "PrintScreen");
        using var vm = Create();
        Assert.False(vm.CanRepairShortcut);
    }

    [Fact]
    public void Only_one_offer_is_shown_when_the_system_is_known_to_hold_the_shortcut()
    {
        _systemOverride = new FakeSystemOverride("PrintScreen");
        using var vm = Create();
        Assert.True(vm.HasSystemOverride);
        Assert.False(vm.CanRepairShortcut);
    }

    [Fact]
    public void Diagnostics_report_the_system_setting()
    {
        _systemOverride = new FakeSystemOverride(repairable: "PrintScreen");
        using var vm = Create();
        Assert.Contains("the system may be using this shortcut", vm.ShortcutDiagnostics);
    }

    [Fact]
    public void No_repair_is_offered_when_nothing_competes_for_the_shortcut()
    {
        using var vm = Create();
        Assert.False(vm.HasSystemOverride);
    }

    [Fact]
    public void Links_open_through_the_shell()
    {
        using var vm = Create();
        vm.OpenRepositoryCommand.Execute(null);
        vm.ReportIssueCommand.Execute(null);
        Assert.Equal([SettingsViewModel.RepositoryUrl, SettingsViewModel.RepositoryUrl + "/issues/new"], _shell.Opened);
    }
}

public class SingleInstanceTests : IDisposable
{
    private readonly string _name = "snipnova-test-" + Guid.NewGuid().ToString("N");

    // Outside Windows a claim leaves its lock file behind; the tests do not.
    public void Dispose() => File.Delete(SingleInstanceService.LockFilePath(_name));

    [Fact]
    public async Task Second_instance_forwards_its_arguments_to_the_first()
    {
        using var primary = new SingleInstanceService(_name);
        using var secondary = new SingleInstanceService(_name);

        Assert.True(primary.TryBecomePrimary());
        Assert.False(secondary.TryBecomePrimary());

        var received = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.ArgumentsReceived += args => received.TrySetResult(args);
        primary.StartListening();

        Assert.True(secondary.TrySendToRunningInstance(["--capture", "rectangle"], timeoutMs: 5000));
        var args = await received.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(["--capture", "rectangle"], args);
    }

    [Fact]
    public async Task Launches_that_arrive_before_a_handler_is_added_are_handed_to_it_in_order()
    {
        // The server starts before the user interface; what comes in meanwhile must not be lost.
        using var primary = new SingleInstanceService(_name);
        using var secondary = new SingleInstanceService(_name);
        Assert.True(primary.TryBecomePrimary());
        primary.StartListening();

        Assert.True(secondary.TrySendToRunningInstance(["--settings"], timeoutMs: 5000));
        Assert.True(secondary.TrySendToRunningInstance(["--capture", "fullscreen"], timeoutMs: 5000));
        await Task.Delay(300, TestContext.Current.CancellationToken);

        var received = new List<string[]>();
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        primary.ArgumentsReceived += args =>
        {
            lock (received)
            {
                received.Add(args);
                if (received.Count == 2) both.TrySetResult();
            }
        };

        await both.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(["--settings"], received[0]);
        Assert.Equal(["--capture", "fullscreen"], received[1]);
    }

    [Fact]
    public async Task Starting_to_listen_twice_delivers_each_launch_once()
    {
        using var primary = new SingleInstanceService(_name);
        using var secondary = new SingleInstanceService(_name);
        Assert.True(primary.TryBecomePrimary());

        var count = 0;
        primary.ArgumentsReceived += _ => Interlocked.Increment(ref count);
        primary.StartListening();
        primary.StartListening();

        Assert.True(secondary.TrySendToRunningInstance(["--settings"], timeoutMs: 5000));
        Assert.True(secondary.TrySendToRunningInstance(["--settings"], timeoutMs: 5000));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (Volatile.Read(ref count) < 2 && DateTime.UtcNow < deadline)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Equal(2, Volatile.Read(ref count));
    }

    [Fact]
    public async Task A_handler_that_throws_does_not_stop_the_server()
    {
        using var primary = new SingleInstanceService(_name);
        using var secondary = new SingleInstanceService(_name);
        Assert.True(primary.TryBecomePrimary());

        var second = new TaskCompletionSource<string[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        primary.ArgumentsReceived += args =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("The first launch fails.");
            second.TrySetResult(args);
        };
        primary.StartListening();

        Assert.True(secondary.TrySendToRunningInstance(["--settings"], timeoutMs: 5000));
        // The server takes a moment to recover, so the next launch waits for it like a real one does.
        Assert.True(secondary.TrySendToRunningInstance(["--quit"], timeoutMs: 5000));
        var args = await second.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(["--quit"], args);
    }

    [Fact]
    public void Sending_without_a_running_instance_fails_fast()
    {
        using var lonely = new SingleInstanceService(_name);
        Assert.False(lonely.TrySendToRunningInstance(["--settings"], timeoutMs: 100));
    }

    [Fact]
    public void The_claim_is_released_on_dispose()
    {
        var first = new SingleInstanceService(_name);
        Assert.True(first.TryBecomePrimary());
        first.Dispose();

        using var second = new SingleInstanceService(_name);
        Assert.True(second.TryBecomePrimary());
    }

    [Fact]
    public void Claiming_twice_keeps_the_claim()
    {
        using var primary = new SingleInstanceService(_name);
        using var secondary = new SingleInstanceService(_name);

        Assert.True(primary.TryBecomePrimary());
        Assert.True(primary.TryBecomePrimary());
        Assert.False(secondary.TryBecomePrimary());
    }

    [Fact]
    public void A_lock_file_left_by_an_instance_that_is_gone_does_not_block_the_next_start()
    {
        // The claim outside Windows is the lock on this file, not the file: a crashed instance leaves the file.
        if (OperatingSystem.IsWindows()) return;
        using (var first = new SingleInstanceService(_name)) Assert.True(first.TryBecomePrimary());
        Assert.True(File.Exists(SingleInstanceService.LockFilePath(_name)));

        using var next = new SingleInstanceService(_name);
        using var late = new SingleInstanceService(_name);
        Assert.True(next.TryBecomePrimary());
        Assert.False(late.TryBecomePrimary());
    }

    [Fact]
    public void The_lock_file_is_private_to_the_user()
    {
        if (OperatingSystem.IsWindows()) return;
        using var primary = new SingleInstanceService(_name);
        Assert.True(primary.TryBecomePrimary());
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(SingleInstanceService.LockFilePath(_name)));
    }
}
