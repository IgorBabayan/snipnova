using Avalonia;
using Avalonia.Controls;
using Snipnova.Infrastructure.Ipc;

namespace Snipnova.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // One instance per user. A later launch hands its command line to the running one and exits,
        // which is also how compositor shortcuts trigger captures on Wayland ("snipnova --capture rectangle").
        using var instance = new SingleInstanceService();
        if (!instance.TryBecomePrimary())
        {
            // Printed because this process exits straight away: when Snipnova is started from a terminal or an
            // IDE, an unexplained exit code 0 looks like a crash.
            Console.WriteLine(instance.TrySendToRunningInstance(args, timeoutMs: 3000)
                ? "Snipnova is already running. This launch was handed to the running instance."
                : "Snipnova is already running but did not respond. Close the other instance and try again.");
            return 0;
        }

        if (Array.Exists(args, a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase))) return 0;

        App.Instance = instance;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont();
}
