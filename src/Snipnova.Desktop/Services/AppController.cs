using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using Snipnova.Application.Abstractions;
using Snipnova.Application.Capture;
using Snipnova.Application.Hotkeys;
using Snipnova.Application.Startup;
using Snipnova.Application.ViewModels;
using Snipnova.Application.Windows;
using Snipnova.Core.Settings;
using Snipnova.Desktop.Controls;
using Snipnova.Desktop.Views;
using Snipnova.Infrastructure.Ipc;

namespace Snipnova.Desktop.Services;

internal static partial class NativeHeap
{
    [System.Runtime.InteropServices.LibraryImport("libc")]
    private static partial int malloc_trim(nuint pad);

    /// <summary>glibc keeps freed native memory (pixel buffers, encoder scratch space) in its arenas; give it back.</summary>
    public static void Trim()
    {
        if (!OperatingSystem.IsLinux()) return;
        try { malloc_trim(0); }
        catch (EntryPointNotFoundException) { /* musl and other C libraries have no malloc_trim */ }
    }
}

public sealed class SettingsWindowService(IServiceProvider services, HostWindowProvider host) : ISettingsWindowService
{
    private readonly SingleWindowGate<SettingsWindow> _gate = new();

    public void Show() => _gate.Show(Create, Open, Activate);

    private SettingsWindow Create() => new(ActivatorUtilities.CreateInstance<SettingsViewModel>(services));

    private void Open(SettingsWindow window)
    {
        host.ActiveWindow = window;
        // Closing the window only releases it; the application keeps running in the background.
        window.Closed += (_, _) =>
        {
            _gate.Release(window);
            if (ReferenceEquals(host.ActiveWindow, window)) host.ActiveWindow = null;
        };
        window.Show();
    }

    private static void Activate(SettingsWindow window)
    {
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
    }
}

public sealed class SystemTrayService : ISystemTrayService, IDisposable
{
    private readonly TrayIcon _icon;
    private readonly IDisposable? _menuPositioner;

    public SystemTrayService(
        AppController controller, ISettingsWindowService settingsWindow, IPlatformCapabilitiesService capabilities,
        ITrayMenuPlacementService? menuPlacement = null)
    {
        var caps = capabilities.Current;
        var menu = new NativeMenu();
        void Add(string header, Action action, bool enabled = true)
        {
            var item = new NativeMenuItem(header) { IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Capture rectangle", () => controller.Capture(CaptureTrigger.Rectangle));
        Add("Capture active window", () => controller.Capture(CaptureTrigger.ActiveWindow), caps.Supports(Core.Capture.CaptureMode.ActiveWindow));
        Add("Capture application", () => controller.Capture(CaptureTrigger.Application), caps.Supports(Core.Capture.CaptureMode.Application));
        Add("Capture fullscreen", () => controller.Capture(CaptureTrigger.Fullscreen));
        menu.Items.Add(new NativeMenuItemSeparator());
        Add("Open screenshot folder", controller.OpenScreenshotFolder);
        Add("Settings", settingsWindow.Show);
        Add("About", controller.ShowAbout);
        menu.Items.Add(new NativeMenuItemSeparator());
        Add("Exit", controller.Exit);

        _icon = new TrayIcon { Icon = AppIcon.WindowIcon, ToolTipText = "Snipnova", Menu = menu };
        // Opening the settings window, not capturing: a capture screenshots the whole desktop and builds an
        // overlay per monitor, which is far too much work to hang off a click on the tray icon. Every capture
        // mode is one item away in the menu below.
        _icon.Clicked += (_, _) => settingsWindow.Show();

        // A TrayIcon is only given a platform implementation once it belongs to the application's icon
        // collection. One that is merely constructed and held never reaches the system tray on any platform.
        TrayIcon.SetIcons(Avalonia.Application.Current!, new TrayIcons { _icon });

        if (menuPlacement is not null) _menuPositioner = TrayMenuPositioner.Attach(menuPlacement);
    }

    public void SetVisible(bool visible) => _icon.IsVisible = visible;

    public void Dispose()
    {
        _menuPositioner?.Dispose();
        if (Avalonia.Application.Current is { } app) TrayIcon.SetIcons(app, new TrayIcons());
        _icon.Dispose();
    }
}

/// <summary>Connects triggers (shortcuts, tray, command line) to the capture coordinator and applies appearance settings.</summary>
public sealed class AppController(
    IServiceProvider services,
    CaptureCoordinator coordinator,
    HotkeyManager hotkeys,
    ISettingsService settings,
    IScreenshotStorageService storage,
    IShellService shell,
    INotificationService notifications,
    SingleInstanceService instance)
{
    private ISystemTrayService? _tray;
    private string? _appliedAppearance;

    public void Start(string[] args)
    {
        ApplyAppearance(settings.Current);
        settings.Changed += s => Dispatcher.UIThread.Post(() =>
        {
            ApplyAppearance(s);
            _tray?.SetVisible(s.General.ShowTrayIcon);
        });

        _tray = services.GetRequiredService<ISystemTrayService>();
        _tray.SetVisible(settings.Current.General.ShowTrayIcon);

        hotkeys.Triggered += trigger => Dispatcher.UIThread.Post(() => Capture(trigger));
        hotkeys.Apply();
        foreach (var binding in hotkeys.Bindings)
            if (binding.State != HotkeyBindingState.Unassigned)
                Console.WriteLine($"[shortcuts] {binding.Label}: {binding.Gesture} -> {binding.State} {binding.Message}".TrimEnd());
        hotkeys.Triggered += trigger => Console.WriteLine($"[shortcuts] received {trigger}");

        // A shortcut the desktop already owns, or one the session cannot register at all, would otherwise
        // leave the user pressing a key that does nothing with no way to find out why.
        if (HotkeyManager.DescribeProblems(hotkeys.Bindings) is { } problem)
            notifications.Show(problem.Message, problem.Detail, isError: true, onClick: () => ShowSettingsSection("Shortcuts"));

        // While the user records a new shortcut the existing ones must not fire.
        HotkeyBox.RecordingChanged += recording =>
        {
            if (recording) services.GetRequiredService<IGlobalHotkeyService>().UnregisterAll();
            else hotkeys.Apply();
        };

        coordinator.SettingsRequested += () => Dispatcher.UIThread.Post(ShowSettings);
        // Program started the server before the user interface; launches that came in meanwhile arrive here now.
        instance.ArgumentsReceived += received => Dispatcher.UIThread.Post(() => HandleArguments(received, firstLaunch: false));
        instance.StartListening();

        var isFirstRun = !settings.HasExistingSettings;
        HandleArguments(args, firstLaunch: true);

        // Write the defaults once, so the next start is no longer a first run and the user has a file to edit.
        // Closing the settings window saves nothing by itself, since nothing was changed.
        if (isFirstRun) _ = settings.SaveAsync();
    }

    public void Capture(CaptureTrigger trigger) => _ = CaptureAndTrimAsync(trigger);

    private async Task CaptureAndTrimAsync(CaptureTrigger trigger)
    {
        if (coordinator.IsBusy) return;
        await coordinator.CaptureAsync(trigger);

        // A capture briefly needs tens of megabytes (frame, overlay textures, encoder buffers). Snipnova then idles
        // for hours, so the memory is handed back to the OS right away instead of waiting for a GC that an idle
        // process would never trigger. Done off the UI thread, after the toast has been shown.
        await Task.Delay(TimeSpan.FromSeconds(3));
        if (coordinator.IsBusy) return;
        _ = Task.Run(() =>
        {
            // Non-blocking: the screenshot itself lives in unmanaged memory and is already released, so there
            // is nothing here worth freezing the application for.
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: false);
            NativeHeap.Trim();
        });
    }

    public void ShowSettings() => services.GetRequiredService<ISettingsWindowService>().Show();

    public void ShowAbout() => ShowSettingsSection("About");

    private void ShowSettingsSection(string section)
    {
        ShowSettings();
        if (services.GetRequiredService<HostWindowProvider>().ActiveWindow?.DataContext is not SettingsViewModel vm) return;
        var index = Array.IndexOf(vm.Sections, section);
        if (index >= 0) vm.SelectedSection = index;
    }

    public void OpenScreenshotFolder()
    {
        var path = storage.ResolveDirectory(settings.Current.Output);
        try
        {
            Directory.CreateDirectory(path);
            shell.OpenFolder(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notifications.Show("Could not open the screenshot folder", ex.Message, isError: true);
        }
    }

    public void Exit()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime) lifetime.Shutdown();
    }

    /// <summary>
    /// Command line: <c>--capture [rectangle|window|application|fullscreen]</c>, <c>--settings</c>, <c>--quit</c>,
    /// <c>--background</c>. A second launch forwards its arguments to the running instance.
    /// </summary>
    public void HandleArguments(string[] args, bool firstLaunch)
    {
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--quit":
                    Exit();
                    return;
                case "--settings":
                    ShowSettings();
                    return;
                case "--capture":
                    var mode = i + 1 < args.Length ? args[i + 1].ToLowerInvariant() : "";
                    Capture(mode switch
                    {
                        "rectangle" or "region" or "area" => CaptureTrigger.Rectangle,
                        "window" or "active" or "activewindow" or "active-window" => CaptureTrigger.ActiveWindow,
                        "application" or "app" => CaptureTrigger.Application,
                        "fullscreen" or "screen" => CaptureTrigger.Fullscreen,
                        _ => CaptureTrigger.Toolbar,
                    });
                    return;
                case "--background":
                    return;
            }
        }

        if (StartupPolicy.ShouldShowSettings(firstLaunch, settings.HasExistingSettings, settings.Current.General.StartMinimized))
            ShowSettings();
    }

    private void ApplyAppearance(AppSettings current)
    {
        var appearance = current.Appearance;
        var signature = $"{appearance.Theme}|{appearance.AccentColor}";
        if (signature == _appliedAppearance || Avalonia.Application.Current is not { } app) return;
        _appliedAppearance = signature;

        app.RequestedThemeVariant = appearance.Theme switch
        {
            ThemePreference.Dark => ThemeVariant.Dark,
            ThemePreference.Light => ThemeVariant.Light,
            _ => ThemeVariant.Default,
        };

        var accent = Color.TryParse(appearance.AccentColor, out var parsed) ? parsed : Color.Parse(AppearanceSettings.DefaultAccent);
        app.Resources["AccentBrush"] = new SolidColorBrush(accent);
        app.Resources["AccentSoftBrush"] = new SolidColorBrush(accent, 0.22);
        // Keep the stock controls (toggle switches, sliders, focus rings) on the same accent.
        app.Resources["SystemAccentColor"] = accent;
        app.Resources["SystemAccentColorDark1"] = Shade(accent, 0.88);
        app.Resources["SystemAccentColorDark2"] = Shade(accent, 0.76);
        app.Resources["SystemAccentColorDark3"] = Shade(accent, 0.64);
        app.Resources["SystemAccentColorLight1"] = Tint(accent, 0.15);
        app.Resources["SystemAccentColorLight2"] = Tint(accent, 0.3);
        app.Resources["SystemAccentColorLight3"] = Tint(accent, 0.45);
    }

    private static Color Shade(Color c, double f) => Color.FromRgb((byte)(c.R * f), (byte)(c.G * f), (byte)(c.B * f));

    private static Color Tint(Color c, double f) =>
        Color.FromRgb((byte)(c.R + (255 - c.R) * f), (byte)(c.G + (255 - c.G) * f), (byte)(c.B + (255 - c.B) * f));
}
