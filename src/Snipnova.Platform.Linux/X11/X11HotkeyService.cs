using Snipnova.Application.Abstractions;
using Snipnova.Core.Input;
using static Snipnova.Platform.Linux.X11.Xlib;

namespace Snipnova.Platform.Linux.X11;

/// <summary>
/// Global shortcuts through passive key grabs on the root window. A dedicated thread sleeps in poll() on the
/// X connection, so no CPU is used until a grabbed key is pressed.
/// </summary>
public sealed unsafe class X11HotkeyService : IGlobalHotkeyService
{
    private static readonly uint[] LockVariants = [0, LockMask, Mod2Mask, LockMask | Mod2Mask];

    private readonly Lock _gate = new();
    private readonly List<(int Keycode, uint Modifiers, string Id)> _grabs = [];
    private readonly nint _display;
    private readonly nuint _root;
    private readonly int _wakeRead, _wakeWrite;
    private readonly Thread _thread;
    private volatile bool _stopping;

    public X11HotkeyService()
    {
        _display = OpenOwnedDisplay();
        _root = XDefaultRootWindow(_display);
        var fds = stackalloc int[2];
        if (pipe(fds) != 0) throw new InvalidOperationException("Could not create the hotkey wake-up pipe.");
        (_wakeRead, _wakeWrite) = (fds[0], fds[1]);
        _thread = new Thread(EventLoop) { IsBackground = true, Name = "Snipnova hotkeys" };
        _thread.Start();
    }

    public event Action<string>? Pressed;

    public HotkeyRegistration Register(string id, HotkeyGesture gesture)
    {
        if (gesture.IsEmpty || ToKeysymName(gesture.Key) is not { } name)
            return new HotkeyRegistration(HotkeyRegistrationStatus.Invalid, "X11 has no keysym for this shortcut.");

        uint modifiers = 0;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Control)) modifiers |= ControlMask;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Alt)) modifiers |= Mod1Mask;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Shift)) modifiers |= ShiftMask;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Meta)) modifiers |= Mod4Mask;

        lock (_gate)
        {
            if (_stopping) return new HotkeyRegistration(HotkeyRegistrationStatus.Unsupported, "The shortcut service has been shut down.");
            var keysym = XStringToKeysym(name);
            int keycode = keysym == 0 ? 0 : XKeysymToKeycode(_display, keysym);
            if (keycode == 0) return new HotkeyRegistration(HotkeyRegistrationStatus.Invalid, $"The X server has no key code for {name}.");

            ResetError();
            // Caps Lock and Num Lock are modifiers to X; grab every combination so they do not disable the shortcut.
            foreach (var variant in LockVariants)
                XGrabKey(_display, keycode, modifiers | variant, _root, 0, GrabModeAsync, GrabModeAsync);
            XSync(_display, 0);
            if (TakeError() != 0)
            {
                foreach (var variant in LockVariants) XUngrabKey(_display, keycode, modifiers | variant, _root);
                XSync(_display, 0);
                TakeError();
                return new HotkeyRegistration(HotkeyRegistrationStatus.Conflict, "XGrabKey was refused: another X11 client already holds this key.");
            }

            _grabs.Add((keycode, modifiers, id));
            return HotkeyRegistration.Registered;
        }
    }

    public void UnregisterAll()
    {
        lock (_gate)
        {
            if (_stopping) return;
            ResetError();
            foreach (var (keycode, modifiers, _) in _grabs)
                foreach (var variant in LockVariants)
                    XUngrabKey(_display, keycode, modifiers | variant, _root);
            XSync(_display, 0);
            TakeError();
            _grabs.Clear();
        }
    }

    public void Dispose()
    {
        if (_stopping) return;
        UnregisterAll();
        _stopping = true;
        byte one = 1;
        write(_wakeWrite, &one, 1);
        _thread.Join(1000);
        lock (_gate) CloseOwnedDisplay(_display);
        close(_wakeRead);
        close(_wakeWrite);
    }

    internal static string? ToKeysymName(string key) => key switch
    {
        { Length: 1 } when char.IsAsciiLetterUpper(key[0]) => key.ToLowerInvariant(),
        { Length: 1 } when char.IsAsciiDigit(key[0]) => key,
        "PrintScreen" => "Print",
        "Space" => "space",
        "Tab" => "Tab",
        "Enter" => "Return",
        "Insert" => "Insert",
        "Delete" => "Delete",
        "Home" => "Home",
        "End" => "End",
        "PageUp" => "Prior",
        "PageDown" => "Next",
        "Left" => "Left",
        "Right" => "Right",
        "Up" => "Up",
        "Down" => "Down",
        "Pause" => "Pause",
        "ScrollLock" => "Scroll_Lock",
        _ when key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 24 => key,
        _ => null,
    };

    private void EventLoop()
    {
        var fds = stackalloc PollFd[2];
        fds[0] = new PollFd { fd = XConnectionNumber(_display), events = 1 };
        fds[1] = new PollFd { fd = _wakeRead, events = 1 };
        const uint relevant = ShiftMask | ControlMask | Mod1Mask | Mod4Mask;

        while (!_stopping)
        {
            string? pressed = null;
            lock (_gate)
            {
                // Drain everything Xlib has already read before sleeping again.
                while (!_stopping && XPending(_display) > 0)
                {
                    XEvent e;
                    XNextEvent(_display, &e);
                    if (e.type != KeyPress) continue;
                    foreach (var (keycode, modifiers, id) in _grabs)
                    {
                        if (keycode != (int)e.key_keycode || modifiers != (e.key_state & relevant)) continue;
                        pressed = id;
                        break;
                    }
                }
            }

            if (pressed is not null) Pressed?.Invoke(pressed);
            if (_stopping) break;
            if (poll(fds, 2, -1) < 0) continue; // EINTR
            if ((fds[1].revents & 1) != 0) break;
        }
    }
}
