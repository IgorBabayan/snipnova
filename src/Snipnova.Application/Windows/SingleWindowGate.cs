namespace Snipnova.Application.Windows;

/// <summary>
/// Keeps a window to a single instance. Requests that arrive while the window is still being built are
/// dropped: building one can pump the message loop, which lets a second tray click (the second half of a
/// double click) run before the first has a window to hand out, and that used to open two windows.
/// </summary>
public sealed class SingleWindowGate<TWindow> where TWindow : class
{
    private TWindow? _window;
    private bool _opening;

    /// <summary>The window while it is open.</summary>
    public TWindow? Current => _window;

    /// <summary>
    /// Opens the window when there is none, then brings it to the front. Returns false when the request was
    /// dropped because the window is being opened right now.
    /// </summary>
    public bool Show(Func<TWindow> create, Action<TWindow> open, Action<TWindow> activate)
    {
        if (_opening) return false;

        if (_window is null)
        {
            _opening = true;
            try
            {
                var created = create();
                _window = created;
                open(created);
            }
            catch
            {
                _window = null;
                throw;
            }
            finally
            {
                _opening = false;
            }
        }

        // Null when the window was closed again while it was opening.
        if (_window is { } window) activate(window);
        return true;
    }

    /// <summary>Forgets <paramref name="window"/> once it has closed. Any other window is left alone.</summary>
    public void Release(TWindow window)
    {
        if (ReferenceEquals(_window, window)) _window = null;
    }
}
