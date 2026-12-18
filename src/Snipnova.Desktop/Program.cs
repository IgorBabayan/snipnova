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
            // Exit code 1 when nobody took the launch, so a script (or a test) can tell that it was lost.
            if (instance.TrySendToRunningInstance(args, timeoutMs: 3000))
            {
                Console.WriteLine("Snipnova is already running. This launch was handed to the running instance.");
                return 0;
            }

            Console.WriteLine("Snipnova is already running but did not respond. Close the other instance and try again.");
            return 1;
        }

        if (Array.Exists(args, a => a.Equals("--quit", StringComparison.OrdinalIgnoreCase))) return 0;

        // Before the user interface, which takes seconds on a busy or slow machine: a launch in that time (a
        // compositor shortcut, a second start racing the autostart) is kept and handled once the application is up,
        // instead of waiting for an answer that comes too late.
        instance.StartListening();

        App.Instance = instance;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont();
}
