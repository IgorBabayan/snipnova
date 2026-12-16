using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Input;
using Snipnova.Platform.Windows.Interop;
using static Snipnova.Platform.Windows.Interop.NativeMethods;

namespace Snipnova.Platform.Windows;

/// <summary>
/// Global shortcuts through RegisterHotKey. A dedicated thread owns the registrations and sleeps in GetMessage,
/// so nothing runs until a shortcut is actually pressed. No administrator rights are involved.
/// <para>
/// Print Screen is the exception. Windows gives that key special treatment (its own clipboard capture, the
/// Snipping Tool option, vendor utilities), and a RegisterHotKey registration for it can succeed and still never
/// be delivered. Shortcuts on Print Screen therefore use a low-level keyboard hook, which sees the key before
/// any of that. The hook exists only while such a shortcut is configured, and its callback does nothing but
/// compare a key code.
/// </para>
/// </summary>
public sealed unsafe class WindowsHotkeyService : IGlobalHotkeyService
{
    // The hook callback is a static function pointer, so it finds the service through this.
    private static WindowsHotkeyService? _hookOwner;

    private readonly List<(uint Modifiers, string Id)> _printScreenBindings = [];
    private nint _hook;
    private bool _printScreenDown;

    private readonly ConcurrentQueue<WorkItem> _work = new();
    private readonly Dictionary<int, string> _ids = [];
    private readonly ManualResetEventSlim _ready = new();
    private readonly Thread _thread;
    private uint _threadId;
    private int _nextId = 1;
    private bool _disposed;
    private volatile bool _loopRunning;
    private volatile string _loopFailure = "";

    public WindowsHotkeyService()
    {
        _thread = new Thread(MessageLoop) { IsBackground = true, Name = "Snipnova hotkeys" };
        _thread.Start();
        // Bounded: a thread that never reports ready must not hold up application start.
        _ready.Wait(5000);
    }

    public event Action<string>? Pressed;

    public HotkeyRegistration Register(string id, HotkeyGesture gesture)
    {
        if (gesture.IsEmpty || !TryGetVirtualKey(gesture.Key, out var vk))
            return new HotkeyRegistration(HotkeyRegistrationStatus.Invalid, "Windows has no virtual key for this shortcut.");

        uint modifiers = MOD_NOREPEAT;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Alt)) modifiers |= 1;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Control)) modifiers |= 2;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Shift)) modifiers |= 4;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Meta)) modifiers |= 8;

        if (vk == VK_SNAPSHOT)
        {
            var wanted = modifiers & ~MOD_NOREPEAT;
            return Invoke(() =>
            {
                if (_hook == 0)
                {
                    _hookOwner = this;
                    _hook = SetWindowsHookEx(WH_KEYBOARD_LL, &OnLowLevelKey, GetModuleHandle(0), 0);
                    if (_hook == 0)
                        return new HotkeyRegistration(HotkeyRegistrationStatus.Invalid,
                            $"The keyboard hook for Print Screen could not be installed (Windows error {Marshal.GetLastPInvokeError()}).");
                }

                _printScreenBindings.Add((wanted, id));
                return HotkeyRegistration.Registered;
            });
        }

        return Invoke(() =>
        {
            var nativeId = _nextId++;
            if (RegisterHotKey(0, nativeId, modifiers, vk))
            {
                _ids[nativeId] = id;
                return HotkeyRegistration.Registered;
            }

            var error = Marshal.GetLastPInvokeError();
            return error == ERROR_HOTKEY_ALREADY_REGISTERED
                ? new HotkeyRegistration(HotkeyRegistrationStatus.Conflict, "RegisterHotKey reported that the shortcut is already taken (error 1409).")
                : new HotkeyRegistration(HotkeyRegistrationStatus.Invalid, $"RegisterHotKey failed with Windows error {error}.");
        });
    }

    public void UnregisterAll() => Invoke(() =>
    {
        foreach (var nativeId in _ids.Keys) UnregisterHotKey(0, nativeId);
        _ids.Clear();
        _printScreenBindings.Clear();
        _printScreenDown = false;
        if (_hook != 0)
        {
            UnhookWindowsHookEx(_hook);
            _hook = 0;
        }

        return HotkeyRegistration.Registered;
    });

    public void Dispose()
    {
        if (_disposed) return;
        UnregisterAll();
        _disposed = true;
        PostThreadMessage(_threadId, WM_QUIT, 0, 0);
        _thread.Join(1000);
        _ready.Dispose();
    }

    internal static bool TryGetVirtualKey(string key, out uint vk)
    {
        vk = key switch
        {
            { Length: 1 } when char.IsAsciiLetterUpper(key[0]) || char.IsAsciiDigit(key[0]) => key[0],
            "PrintScreen" => 0x2C,
            "Space" => 0x20,
            "Tab" => 0x09,
            "Enter" => 0x0D,
            "Insert" => 0x2D,
            "Delete" => 0x2E,
            "Home" => 0x24,
            "End" => 0x23,
            "PageUp" => 0x21,
            "PageDown" => 0x22,
            "Left" => 0x25,
            "Up" => 0x26,
            "Right" => 0x27,
            "Down" => 0x28,
            "Pause" => 0x13,
            "ScrollLock" => 0x91,
            _ when key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var n) && n is >= 1 and <= 24 => (uint)(0x70 + n - 1),
            _ => 0,
        };
        return vk != 0;
    }

    private HotkeyRegistration Invoke(Func<HotkeyRegistration> action)
    {
        if (_disposed) return new HotkeyRegistration(HotkeyRegistrationStatus.Unsupported, "The shortcut service has been shut down.");
        if (GetCurrentThreadId() == _threadId) return action();

        // Fail fast rather than making the caller, which is the UI thread, wait out a timeout per shortcut.
        if (!_loopRunning)
            return new HotkeyRegistration(HotkeyRegistrationStatus.Unsupported,
                _loopFailure.Length > 0 ? _loopFailure : "The shortcut thread is not running.");

        var item = new WorkItem(action);
        _work.Enqueue(item);
        if (!PostThreadMessage(_threadId, WM_APP, 0, 0))
            return new HotkeyRegistration(HotkeyRegistrationStatus.Unsupported, "The shortcut thread could not be reached.");

        // The event is deliberately not disposed here: on a timeout the work item may still complete, and
        // setting a disposed event would throw on the message loop thread and take the loop down with it.
        return item.Done.Wait(1000)
            ? item.Result
            : new HotkeyRegistration(HotkeyRegistrationStatus.Unsupported, "The shortcut thread did not answer in time.");
    }

    /// <summary>
    /// Runs on the shortcut thread for every key event in the session, so it must stay trivial: anything that is
    /// not Print Screen is passed on after one comparison.
    /// </summary>
    [UnmanagedCallersOnly]
    private static nint OnLowLevelKey(int code, nuint wParam, nint lParam)
    {
        var owner = _hookOwner;
        if (code < 0 || owner is null || ((KBDLLHOOKSTRUCT*)lParam)->vkCode != VK_SNAPSHOT)
            return CallNextHookEx(0, code, wParam, lParam);

        var message = (uint)wParam;
        if (message is WM_KEYUP or WM_SYSKEYUP)
        {
            // Swallow the release only when the press was ours, so other tools never see half a key stroke.
            var wasOurs = owner._printScreenDown;
            owner._printScreenDown = false;
            return wasOurs ? 1 : CallNextHookEx(0, code, wParam, lParam);
        }

        uint held = 0;
        if (GetAsyncKeyState(0x12) < 0) held |= 1;                                 // Alt
        if (GetAsyncKeyState(0x11) < 0) held |= 2;                                 // Ctrl
        if (GetAsyncKeyState(0x10) < 0) held |= 4;                                 // Shift
        if (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0) held |= 8;   // Win

        foreach (var (modifiers, id) in owner._printScreenBindings)
        {
            if (modifiers != held) continue;
            // Auto-repeat while the key is held must not start a second capture.
            if (!owner._printScreenDown)
            {
                owner._printScreenDown = true;
                // With Print Screen swallowed, Alt or Win would look as if it had been pressed on its own, and
                // releasing it would open the window menu or the Start menu. An unassigned key in between
                // prevents that.
                if ((modifiers & (1 | 8)) != 0)
                {
                    SendKeyEvent(VK_MENU_MASK, 0, 0, 0);
                    SendKeyEvent(VK_MENU_MASK, 0, KEYEVENTF_KEYUP, 0);
                }

                owner.Pressed?.Invoke(id);
            }

            return 1;
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private sealed class WorkItem(Func<HotkeyRegistration> action)
    {
        public readonly ManualResetEventSlim Done = new();
        public HotkeyRegistration Result { get; private set; }

        public void Run()
        {
            try { Result = action(); }
            finally { Done.Set(); }
        }
    }

    private void MessageLoop()
    {
        _threadId = GetCurrentThreadId();
        // Touching the queue creates it, so PostThreadMessage cannot race with thread start-up.
        PeekMessage(out _, 0, 0, 0, 0);
        _loopRunning = true;
        _ready.Set();

        try
        {
            while (GetMessage(out var msg, 0, 0, 0) > 0)
            {
                if (msg.message == WM_HOTKEY)
                {
                    if (_ids.TryGetValue((int)msg.wParam, out var id)) Pressed?.Invoke(id);
                }
                else if (msg.message == WM_APP)
                {
                    while (_work.TryDequeue(out var work)) work.Run();
                }
            }
        }
        catch (Exception ex)
        {
            // Without this the loop would die silently and every later call would wait out its timeout.
            _loopFailure = $"The shortcut thread stopped: {ex.Message}";
        }
        finally
        {
            _loopRunning = false;
            if (_hook != 0)
            {
                UnhookWindowsHookEx(_hook);
                _hook = 0;
            }

            _ready.Set();
            // Release anything still queued so no caller waits for a loop that is gone.
            while (_work.TryDequeue(out var work)) work.Run();
        }
    }
}
