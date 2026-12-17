namespace Snipnova.Application.Windows;

/// <summary>The few window system calls <see cref="ForegroundActivator"/> is built from.</summary>
public interface IForegroundWindowApi
{
    /// <summary>Asks the system to make the window the foreground window. False when the system refused.</summary>
    bool TrySetForeground(nint window);

    /// <summary>Injects an input event that changes nothing, which makes this process the last one to have produced input.</summary>
    void SendNeutralInput();

    /// <summary>
    /// Joins the calling thread's input state with the thread that owns the foreground window, or parts them
    /// again. False when there is no other foreground thread to join or the system refused.
    /// </summary>
    bool AttachToForegroundThread(bool attach);
}

/// <summary>
/// Brings a window to the foreground on systems that only let the process that received the last input event
/// do so. A shortcut delivered as a hotkey message counts as such an event; one seen by a keyboard hook, which
/// is how Print Screen arrives on Windows, does not. Without the foreground the capture overlay is visible but
/// never gets the keyboard, so Esc, Enter and every other key go to the application underneath.
/// </summary>
public static class ForegroundActivator
{
    /// <summary>
    /// Returns true when the window was made the foreground window. Each step is tried only when the cheaper
    /// one before it was refused, so the usual case costs a single call.
    /// </summary>
    public static bool Activate<TApi>(nint window, TApi api) where TApi : IForegroundWindowApi
    {
        if (window == 0) return false;
        if (api.TrySetForeground(window)) return true;

        api.SendNeutralInput();
        if (api.TrySetForeground(window)) return true;

        // Last resort: a thread that shares its input state with the foreground thread may take the foreground.
        if (!api.AttachToForegroundThread(true)) return false;
        try
        {
            return api.TrySetForeground(window);
        }
        finally
        {
            api.AttachToForegroundThread(false);
        }
    }
}
