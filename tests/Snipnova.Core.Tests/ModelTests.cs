using Snipnova.Core.Capture;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Core.Settings;
using Snipnova.Core.Storage;

namespace Snipnova.Core.Tests;

public class FilenamePatternTests
{
    private static readonly DateTime Timestamp = new(2026, 12, 16, 17, 30, 45, 123);

    [Fact]
    public void Default_pattern_matches_the_documented_example() =>
        Assert.Equal("Screenshot_2026-12-16_17-30-45.png", FilenamePattern.FormatWithExtension(FilenamePattern.Default, Timestamp, ImageFormat.Png));

    [Theory]
    [InlineData(ImageFormat.Png, ".png")]
    [InlineData(ImageFormat.Jpeg, ".jpg")]
    [InlineData(ImageFormat.WebP, ".webp")]
    [InlineData(ImageFormat.Bmp, ".bmp")]
    public void Extension_follows_the_configured_format(ImageFormat format, string extension) =>
        Assert.EndsWith(extension, FilenamePattern.FormatWithExtension("shot_HH-mm", Timestamp, format));

    [Fact]
    public void Tokens_inside_words_are_left_alone() =>
        Assert.Equal("Summary_16_26.123", FilenamePattern.Format("Summary_dd_yy.fff", Timestamp));

    [Fact]
    public void Literal_words_containing_token_letters_survive() =>
        Assert.Equal("Glass_Hammer_2026", FilenamePattern.Format("Glass_Hammer_yyyy", Timestamp));

    [Fact]
    public void Invalid_path_characters_are_replaced() =>
        Assert.Equal("a_b_c_17", FilenamePattern.Format("a/b:c?HH", Timestamp));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("///")]
    public void Empty_or_unusable_patterns_fall_back_to_the_default(string? pattern)
    {
        var name = FilenamePattern.Format(pattern, Timestamp);
        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.DoesNotContain('/', name);
    }

    [Fact]
    public void An_extension_typed_into_the_pattern_is_not_duplicated() =>
        Assert.Equal("shot_2026.jpg", FilenamePattern.FormatWithExtension("shot_yyyy.png", Timestamp, ImageFormat.Jpeg));
}

public class FileCollisionResolverTests
{
    [Fact]
    public void Returns_the_plain_name_when_it_is_free() =>
        Assert.Equal(Path.Combine("dir", "shot.png"), FileCollisionResolver.Resolve("dir", "shot", ".png", _ => false));

    [Fact]
    public void Appends_the_first_free_counter()
    {
        var taken = new HashSet<string> { Path.Combine("dir", "shot.png"), Path.Combine("dir", "shot (2).png") };
        Assert.Equal(Path.Combine("dir", "shot (3).png"), FileCollisionResolver.Resolve("dir", "shot", ".png", taken.Contains));
    }

    [Fact]
    public void Can_resume_from_a_given_attempt() =>
        Assert.Equal(Path.Combine("dir", "shot (5).png"), FileCollisionResolver.Resolve("dir", "shot", ".png", _ => false, startAt: 5));
}

public class ImageFormatTests
{
    [Theory]
    [InlineData(".PNG", ImageFormat.Png)]
    [InlineData("jpeg", ImageFormat.Jpeg)]
    [InlineData(".jpg", ImageFormat.Jpeg)]
    [InlineData(".webp", ImageFormat.WebP)]
    [InlineData("bmp", ImageFormat.Bmp)]
    public void TryFromExtension_recognises_supported_formats(string extension, ImageFormat expected)
    {
        Assert.True(ImageFormatExtensions.TryFromExtension(extension, out var format));
        Assert.Equal(expected, format);
    }

    [Fact]
    public void Unknown_extensions_are_rejected() => Assert.False(ImageFormatExtensions.TryFromExtension(".gif", out _));

    [Fact]
    public void Only_jpeg_and_webp_are_lossy() =>
        Assert.Equal([ImageFormat.Jpeg, ImageFormat.WebP], Enum.GetValues<ImageFormat>().Where(f => f.IsLossy()));
}

public class HotkeyGestureTests
{
    [Theory]
    [InlineData("PrintScreen", HotkeyModifiers.None, "PrintScreen")]
    [InlineData("prtsc", HotkeyModifiers.None, "PrintScreen")]
    [InlineData("ctrl + shift + s", HotkeyModifiers.Control | HotkeyModifiers.Shift, "S")]
    [InlineData("Alt+F4", HotkeyModifiers.Alt, "F4")]
    [InlineData("Win+Shift+pagedown", HotkeyModifiers.Meta | HotkeyModifiers.Shift, "PageDown")]
    [InlineData("Ctrl+5", HotkeyModifiers.Control, "5")]
    public void Parses_and_canonicalizes(string text, HotkeyModifiers modifiers, string key)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture));
        Assert.Equal(new HotkeyGesture(modifiers, key), gesture);
        Assert.Equal(gesture, HotkeyGesture.Parse(gesture.ToString()));
    }

    [Theory]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+A+B")]
    [InlineData("F25")]
    [InlineData("Hyper+X")]
    [InlineData("Ctrl+Shift")]
    public void Rejects_invalid_gestures(string text) => Assert.False(HotkeyGesture.TryParse(text, out _));

    [Fact]
    public void Empty_text_is_a_valid_unassigned_gesture()
    {
        Assert.True(HotkeyGesture.TryParse("", out var gesture));
        Assert.True(gesture.IsEmpty);
        Assert.Equal("", gesture.ToString());
    }

    [Fact]
    public void Modifier_order_does_not_matter_for_equality() =>
        Assert.Equal(HotkeyGesture.Parse("Shift+Ctrl+A"), HotkeyGesture.Parse("Ctrl+Shift+A"));
}

public class AppSettingsTests
{
    [Fact]
    public void Defaults_match_the_specification()
    {
        var s = new AppSettings();
        Assert.Equal("PrintScreen", s.Shortcuts.OpenToolbar);
        Assert.Equal("Shift+PrintScreen", s.Shortcuts.Rectangle);
        Assert.Equal("Alt+PrintScreen", s.Shortcuts.ActiveWindow);
        Assert.Equal("Ctrl+PrintScreen", s.Shortcuts.Application);
        Assert.Equal("Ctrl+Shift+PrintScreen", s.Shortcuts.Fullscreen);
        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.Equal(CaptureMode.Rectangle, s.General.DefaultMode);
        Assert.True(s.Output.CopyToClipboard);
        Assert.False(s.Output.SaveToFile);
        Assert.Equal(ImageFormat.Png, s.Output.Format);
        Assert.Equal("Screenshot_yyyy-MM-dd_HH-mm-ss", s.Output.FilenamePattern);
        Assert.Null(s.Output.Directory);
        Assert.Equal(0, s.Capture.DelaySeconds);
    }

    [Theory]
    [InlineData("PrtSc", HotkeyModifiers.None)]
    [InlineData("Shift+PrtSc", HotkeyModifiers.Shift)]
    [InlineData("Alt + PrtSc", HotkeyModifiers.Alt)]
    [InlineData("Ctrl+PrtSc", HotkeyModifiers.Control)]
    [InlineData("Ctrl + Shift + PrtSc", HotkeyModifiers.Control | HotkeyModifiers.Shift)]
    public void Default_shortcuts_are_distinct_print_screen_gestures(string text, HotkeyModifiers modifiers)
    {
        var s = new ShortcutSettings();
        string[] defaults = [s.OpenToolbar, s.Rectangle, s.ActiveWindow, s.Application, s.Fullscreen];
        Assert.Equal(defaults.Length, defaults.Select(HotkeyGesture.Parse).Distinct().Count());
        Assert.Contains(new HotkeyGesture(modifiers, "PrintScreen"), defaults.Select(HotkeyGesture.Parse));
        Assert.Equal(new HotkeyGesture(modifiers, "PrintScreen"), HotkeyGesture.Parse(text));
    }

    [Fact]
    public void Older_settings_adopt_the_default_mode_shortcuts_without_overriding_the_user()
    {
        var s = new AppSettings
        {
            SchemaVersion = 1,
            // The toolbar already uses what would become the rectangle default.
            Shortcuts = { OpenToolbar = "shift+prtsc", Rectangle = "", ActiveWindow = "F9", Application = "", Fullscreen = null! },
        }.Normalize();

        Assert.Equal(AppSettings.CurrentSchemaVersion, s.SchemaVersion);
        Assert.Equal("shift+prtsc", s.Shortcuts.OpenToolbar);
        Assert.Equal("", s.Shortcuts.Rectangle);
        Assert.Equal("F9", s.Shortcuts.ActiveWindow);
        Assert.Equal("Ctrl+PrintScreen", s.Shortcuts.Application);
        Assert.Equal("Ctrl+Shift+PrintScreen", s.Shortcuts.Fullscreen);
    }

    [Fact]
    public void Current_settings_keep_cleared_shortcuts_cleared()
    {
        var s = new AppSettings { Shortcuts = { Rectangle = "", Fullscreen = "" } }.Normalize();
        Assert.Equal("", s.Shortcuts.Rectangle);
        Assert.Equal("", s.Shortcuts.Fullscreen);
    }

    [Fact]
    public void Normalize_repairs_out_of_range_values()
    {
        var s = new AppSettings
        {
            Output = { Quality = 400, Format = (ImageFormat)99, FilenamePattern = " ", CopyToClipboard = false, SaveToFile = false, Directory = "  " },
            Capture = { OverlayOpacity = 7, DelaySeconds = 4 },
            Appearance = { AccentColor = "purple", Theme = (ThemePreference)42 },
            General = { DefaultMode = (CaptureMode)17 },
        }.Normalize();

        Assert.Equal(100, s.Output.Quality);
        Assert.Equal(ImageFormat.Png, s.Output.Format);
        Assert.Equal(FilenamePattern.Default, s.Output.FilenamePattern);
        Assert.True(s.Output.CopyToClipboard);
        Assert.Null(s.Output.Directory);
        Assert.Equal(0.9, s.Capture.OverlayOpacity);
        Assert.Equal(0, s.Capture.DelaySeconds);
        Assert.Equal(AppearanceSettings.DefaultAccent, s.Appearance.AccentColor);
        Assert.Equal(ThemePreference.System, s.Appearance.Theme);
        Assert.Equal(CaptureMode.Rectangle, s.General.DefaultMode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(10)]
    public void Allowed_delays_are_kept(int delay) =>
        Assert.Equal(delay, new AppSettings { Capture = { DelaySeconds = delay } }.Normalize().Capture.DelaySeconds);

    [Fact]
    public void InitialMode_uses_the_last_mode_only_when_asked_to()
    {
        var s = new AppSettings { General = { DefaultMode = CaptureMode.Rectangle, LastMode = CaptureMode.Fullscreen } };
        Assert.Equal(CaptureMode.Rectangle, s.InitialMode);
        s.General.RememberLastMode = true;
        Assert.Equal(CaptureMode.Fullscreen, s.InitialMode);
    }
}

public class PlatformCapabilitiesTests
{
    private static Func<string, string?> Env(params (string Key, string Value)[] values) =>
        key => values.FirstOrDefault(v => v.Key == key).Value;

    [Fact]
    public void Detects_x11_sessions()
    {
        var session = LinuxSession.Detect(Env(("XDG_SESSION_TYPE", "x11"), ("DISPLAY", ":0"), ("XDG_CURRENT_DESKTOP", "KDE")));
        Assert.Equal(new LinuxSession(LinuxSessionType.X11, LinuxDesktop.Kde), session);
    }

    [Fact]
    public void Wayland_wins_over_the_xwayland_display()
    {
        var session = LinuxSession.Detect(Env(("WAYLAND_DISPLAY", "wayland-1"), ("DISPLAY", ":1"), ("XDG_CURRENT_DESKTOP", "ubuntu:GNOME")));
        Assert.Equal(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Gnome), session);
    }

    [Fact]
    public void Detects_hyprland_from_its_instance_signature()
    {
        var session = LinuxSession.Detect(Env(("XDG_SESSION_TYPE", "wayland"), ("HYPRLAND_INSTANCE_SIGNATURE", "abc")));
        Assert.Equal(new LinuxSession(LinuxSessionType.Wayland, LinuxDesktop.Hyprland), session);
    }

    [Fact]
    public void No_display_means_unknown_and_nothing_is_supported()
    {
        var caps = PlatformCapabilities.ForLinux(LinuxSession.Detect(Env()));
        Assert.False(caps.ScreenCapture);
        Assert.All(Enum.GetValues<CaptureMode>(), mode => Assert.False(caps.Supports(mode)));
    }

    [Fact]
    public void Windows_supports_every_mode()
    {
        var caps = PlatformCapabilities.ForWindows();
        Assert.All(Enum.GetValues<CaptureMode>(), mode => Assert.True(caps.Supports(mode)));
        Assert.True(caps.GlobalHotkeys);
        Assert.Contains("Print screen", caps.HotkeyGuidance);
    }

    [Fact]
    public void X11_supports_every_mode_and_reports_compositing()
    {
        var session = new LinuxSession(LinuxSessionType.X11, LinuxDesktop.Other);
        Assert.All(Enum.GetValues<CaptureMode>(), mode => Assert.True(PlatformCapabilities.ForLinux(session).Supports(mode)));
        Assert.False(PlatformCapabilities.ForLinux(session).OccludedWindowCapture);
        Assert.True(PlatformCapabilities.ForLinux(session, compositingManager: true).OccludedWindowCapture);
    }

    [Theory]
    [InlineData(LinuxDesktop.Gnome)]
    [InlineData(LinuxDesktop.Kde)]
    [InlineData(LinuxDesktop.Hyprland)]
    [InlineData(LinuxDesktop.Other)]
    public void Wayland_never_claims_window_access_or_key_grabs(LinuxDesktop desktop)
    {
        var caps = PlatformCapabilities.ForLinux(new LinuxSession(LinuxSessionType.Wayland, desktop));
        Assert.True(caps.Supports(CaptureMode.Rectangle));
        Assert.True(caps.Supports(CaptureMode.Fullscreen));
        Assert.False(caps.Supports(CaptureMode.ActiveWindow));
        Assert.False(caps.Supports(CaptureMode.Application));
        Assert.NotNull(caps.UnavailableReason(CaptureMode.Application));
        Assert.False(caps.GlobalHotkeys);
        Assert.False(caps.CursorCapture);
        Assert.True(caps.CaptureNeedsUserConsent);
        Assert.Contains("snipnova --capture rectangle", caps.HotkeyGuidance);
    }
}

public class LinuxDesktopEntryTests
{
    [Fact]
    public void Plain_paths_are_written_verbatim()
    {
        var entry = LinuxDesktopEntry.Build("/opt/snipnova/Snipnova");
        Assert.Contains("\nExec=/opt/snipnova/Snipnova --background\n", entry);
        Assert.StartsWith("[Desktop Entry]\n", entry);
        Assert.Contains("\nType=Application\n", entry);
    }

    [Fact]
    public void Paths_with_reserved_characters_are_quoted_and_escaped()
    {
        var entry = LinuxDesktopEntry.Build("/home/me/My Apps/Snip$nova\"x");
        Assert.Contains("\nExec=\"/home/me/My Apps/Snip\\$nova\\\"x\" --background\n", entry);
    }
}
