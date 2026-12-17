using System.Diagnostics;
using Snipnova.Application.Abstractions;

namespace Snipnova.Infrastructure.Shell;

public sealed class ShellService : IShellService
{
    public void OpenFolder(string path) => Launch(path);

    public void OpenFile(string path)
    {
        if (File.Exists(path)) Launch(path);
    }

    public void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http") Launch(uri.AbsoluteUri);
    }

    private static void Launch(string target)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            else
            {
                var info = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                info.ArgumentList.Add(target);
                using var _ = Process.Start(info);
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            // Nothing sensible to do when the desktop has no handler.
        }
    }
}
