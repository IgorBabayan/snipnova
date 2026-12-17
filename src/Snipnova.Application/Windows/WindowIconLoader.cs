using Snipnova.Core.Imaging;

namespace Snipnova.Application.Windows;

/// <summary>
/// Fetches window icons without ever making the UI thread wait. Reading an icon means asking another process
/// for it, and a process that is busy can take seconds to answer; done while drawing, that froze the capture
/// overlay as soon as application mode highlighted a window. Each icon is requested once.
/// <para>All members must be used on the UI thread; only the request itself runs on the thread pool.</para>
/// </summary>
/// <param name="load">Reads the icon of a window. Runs on the thread pool.</param>
/// <param name="convert">Turns the pixels into something drawable. Runs on the UI thread.</param>
/// <param name="post">Queues an action on the UI thread.</param>
/// <param name="loaded">Called on the UI thread when an icon that was asked for has become available.</param>
public sealed class WindowIconLoader<TIcon>(
    Func<nint, PixelBuffer?> load, Func<PixelBuffer, TIcon> convert, Action<Action> post, Action loaded) : IDisposable
    where TIcon : class, IDisposable
{
    // Holds null while an icon is on its way, and for good when the window has none.
    private readonly Dictionary<nint, TIcon?> _icons = [];
    private bool _disposed;

    /// <summary>The icon when it is already there; otherwise null, and the first call for a window requests it.</summary>
    public TIcon? Get(nint handle)
    {
        if (_disposed) return null;
        if (_icons.TryGetValue(handle, out var icon)) return icon;
        _icons.Add(handle, null);
        _ = Task.Run(() => Load(handle));
        return null;
    }

    private void Load(nint handle)
    {
        PixelBuffer? pixels;
        try
        {
            pixels = load(handle);
        }
        catch (Exception)
        {
            // An icon is decoration; a window without one is still capturable.
            return;
        }

        if (pixels is not null) post(() => Store(handle, pixels));
    }

    private void Store(nint handle, PixelBuffer pixels)
    {
        using (pixels)
        {
            // The capture may well be over by the time a slow window answers.
            if (_disposed) return;
            try
            {
                _icons[handle] = convert(pixels);
            }
            catch (Exception)
            {
                return;
            }
        }

        loaded();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var icon in _icons.Values) icon?.Dispose();
        _icons.Clear();
    }
}
