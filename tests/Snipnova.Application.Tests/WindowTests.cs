using System.Collections.Concurrent;
using Snipnova.Application.Windows;
using Snipnova.Core.Imaging;

namespace Snipnova.Application.Tests;

public class SingleWindowGateTests
{
    private sealed class FakeWindow;

    private readonly SingleWindowGate<FakeWindow> _gate = new();
    private readonly List<FakeWindow> _opened = [];
    private readonly List<FakeWindow> _activated = [];
    private int _created;

    private FakeWindow Create()
    {
        _created++;
        return new FakeWindow();
    }

    private bool Show() => _gate.Show(Create, _opened.Add, _activated.Add);

    [Fact]
    public void Repeated_requests_open_one_window_and_bring_it_to_the_front()
    {
        Assert.True(Show());
        Assert.True(Show());
        Assert.True(Show());

        Assert.Equal(1, _created);
        Assert.Same(_gate.Current, Assert.Single(_opened));
        Assert.Equal(3, _activated.Count);
        Assert.All(_activated, window => Assert.Same(_gate.Current, window));
    }

    [Fact]
    public void A_request_that_arrives_while_the_window_is_being_built_is_dropped()
    {
        // The second click of a double click, dispatched from inside the first one.
        var nested = new List<bool>();
        var shown = _gate.Show(
            () =>
            {
                nested.Add(Show());
                return Create();
            },
            window =>
            {
                _opened.Add(window);
                nested.Add(Show());
            },
            _activated.Add);

        Assert.True(shown);
        Assert.Equal([false, false], nested);
        Assert.Equal(1, _created);
        Assert.Single(_opened);
        Assert.Single(_activated);
    }

    [Fact]
    public void A_closed_window_is_replaced_by_a_new_one()
    {
        Show();
        var first = _gate.Current!;
        _gate.Release(first);
        Assert.Null(_gate.Current);

        Show();
        Assert.Equal(2, _created);
        Assert.NotSame(first, _gate.Current);
    }

    [Fact]
    public void Releasing_a_window_that_is_not_the_current_one_changes_nothing()
    {
        Show();
        var current = _gate.Current;
        _gate.Release(new FakeWindow());
        Assert.Same(current, _gate.Current);
    }

    [Fact]
    public void A_window_closed_while_it_opens_is_not_activated()
    {
        Assert.True(_gate.Show(Create, _gate.Release, _activated.Add));
        Assert.Null(_gate.Current);
        Assert.Empty(_activated);
    }

    [Fact]
    public void A_failed_open_leaves_the_gate_usable()
    {
        Assert.Throws<InvalidOperationException>(() =>
            _gate.Show(Create, _ => throw new InvalidOperationException("no display"), _activated.Add));
        Assert.Null(_gate.Current);

        Assert.True(Show());
        Assert.NotNull(_gate.Current);
        Assert.Single(_activated);
    }
}

public class ForegroundActivatorTests
{
    private const nint Overlay = 42;

    /// <summary>A window system that hands out the foreground only after the given steps were taken.</summary>
    private sealed class FakeForegroundApi(bool needsInput = false, bool needsAttach = false, bool canAttach = true) : IForegroundWindowApi
    {
        private bool _inputSent;
        private bool _attached;

        public List<string> Calls { get; } = [];
        public nint Foreground { get; private set; }

        public bool TrySetForeground(nint window)
        {
            Calls.Add("set");
            if ((needsInput && !_inputSent) || (needsAttach && !_attached)) return false;
            Foreground = window;
            return true;
        }

        public void SendNeutralInput()
        {
            Calls.Add("input");
            _inputSent = true;
        }

        public bool AttachToForegroundThread(bool attach)
        {
            Calls.Add(attach ? "attach" : "detach");
            if (attach && !canAttach) return false;
            _attached = attach;
            return true;
        }
    }

    [Fact]
    public void A_window_the_system_accepts_right_away_costs_a_single_call()
    {
        // A shortcut that arrived as a hotkey message: this process already owns the last input event.
        var api = new FakeForegroundApi();
        Assert.True(ForegroundActivator.Activate(Overlay, api));
        Assert.Equal(Overlay, api.Foreground);
        Assert.Equal(["set"], api.Calls);
    }

    [Fact]
    public void A_refused_window_takes_the_foreground_after_a_neutral_input_event()
    {
        // Print Screen is seen by a keyboard hook, which gives the process no right to the foreground.
        var api = new FakeForegroundApi(needsInput: true);
        Assert.True(ForegroundActivator.Activate(Overlay, api));
        Assert.Equal(Overlay, api.Foreground);
        Assert.Equal(["set", "input", "set"], api.Calls);
    }

    [Fact]
    public void A_window_still_refused_is_activated_through_the_foreground_thread_and_detached_again()
    {
        var api = new FakeForegroundApi(needsInput: true, needsAttach: true);
        Assert.True(ForegroundActivator.Activate(Overlay, api));
        Assert.Equal(Overlay, api.Foreground);
        Assert.Equal(["set", "input", "set", "attach", "set", "detach"], api.Calls);
    }

    [Fact]
    public void Without_a_foreground_thread_to_join_the_attempt_ends_without_detaching()
    {
        var api = new FakeForegroundApi(needsAttach: true, canAttach: false);
        Assert.False(ForegroundActivator.Activate(Overlay, api));
        Assert.Equal(0, api.Foreground);
        Assert.Equal(["set", "input", "set", "attach"], api.Calls);
    }

    [Fact]
    public void No_window_means_no_calls()
    {
        var api = new FakeForegroundApi();
        Assert.False(ForegroundActivator.Activate(0, api));
        Assert.Empty(api.Calls);
    }

    private sealed class ThrowingForegroundApi : IForegroundWindowApi
    {
        private bool _attached;
        public bool Detached { get; private set; }

        public bool TrySetForeground(nint window) => _attached ? throw new InvalidOperationException("window is gone") : false;
        public void SendNeutralInput() { }

        public bool AttachToForegroundThread(bool attach)
        {
            if (!attach) Detached = true;
            _attached = attach;
            return true;
        }
    }

    [Fact]
    public void The_input_state_is_parted_again_even_when_activation_fails()
    {
        var api = new ThrowingForegroundApi();
        Assert.Throws<InvalidOperationException>(() => ForegroundActivator.Activate(Overlay, api));
        Assert.True(api.Detached);
    }
}

public sealed class WindowIconLoaderTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private sealed class FakeIcon : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    // Stands in for the dispatcher: whatever is posted runs when the test, as the UI thread, takes it out.
    private readonly BlockingCollection<Action> _uiQueue = [];
    private readonly ManualResetEventSlim _answer = new();
    private readonly List<PixelBuffer> _converted = [];
    private int _requests;
    private int _loaded;

    public void Dispose()
    {
        _answer.Set();
        _uiQueue.Dispose();
    }

    private static PixelBuffer Pixels() => PixelBuffer.Allocate(2, 2, isOpaque: false);

    private WindowIconLoader<FakeIcon> Create(Func<nint, PixelBuffer?> load) => new(
        handle =>
        {
            Interlocked.Increment(ref _requests);
            return load(handle);
        },
        pixels =>
        {
            _converted.Add(pixels);
            return new FakeIcon();
        },
        _uiQueue.Add, () => _loaded++);

    private void RunPosted()
    {
        Assert.True(_uiQueue.TryTake(out var action, Timeout), "Nothing was posted to the UI thread.");
        action();
    }

    [Fact]
    public void A_window_that_does_not_answer_never_holds_up_the_caller()
    {
        var caller = Environment.CurrentManagedThreadId;
        var loadThread = 0;
        using var loader = Create(_ =>
        {
            loadThread = Environment.CurrentManagedThreadId;
            _answer.Wait(Timeout);
            return Pixels();
        });

        // The overlay asks again on every frame; all of them return at once while the window stays silent.
        for (var i = 0; i < 5; i++) Assert.Null(loader.Get(1));
        Assert.False(_answer.IsSet);
        Assert.Empty(_uiQueue);

        _answer.Set();
        RunPosted();
        Assert.NotNull(loader.Get(1));
        Assert.NotEqual(caller, loadThread);
        Assert.Equal((1, 1), (_requests, _loaded));
    }

    [Fact]
    public void A_slow_window_does_not_delay_the_icon_of_another_one()
    {
        using var loader = Create(handle =>
        {
            if (handle == 1) _answer.Wait(Timeout);
            return Pixels();
        });

        Assert.Null(loader.Get(1));
        Assert.Null(loader.Get(2));
        RunPosted();
        Assert.NotNull(loader.Get(2));
        Assert.Null(loader.Get(1));
    }

    [Fact]
    public void An_icon_that_arrives_after_the_capture_is_dropped()
    {
        var loader = Create(_ =>
        {
            _answer.Wait(Timeout);
            return Pixels();
        });
        loader.Get(1);
        loader.Dispose();

        _answer.Set();
        RunPosted();
        Assert.Empty(_converted);
        Assert.Equal(0, _loaded);
        Assert.Null(loader.Get(1));
        Assert.Equal(1, _requests);
    }

    [Fact]
    public void Icons_and_their_pixels_are_released()
    {
        var loader = Create(_ => Pixels());
        loader.Get(1);
        RunPosted();
        var icon = loader.Get(1)!;
        Assert.True(Assert.Single(_converted).IsDisposed);
        Assert.False(icon.Disposed);

        loader.Dispose();
        Assert.True(icon.Disposed);
    }

    [Fact]
    public void Windows_without_a_readable_icon_are_asked_only_once()
    {
        using var loader = Create(handle => handle switch
        {
            1 => null,
            2 => throw new InvalidOperationException("window is gone"),
            _ => Pixels(),
        });

        loader.Get(1);
        loader.Get(2);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref _requests) == 2, Timeout));
        Assert.Null(loader.Get(1));
        Assert.Null(loader.Get(2));

        // Neither of them keeps a later window from getting its icon.
        loader.Get(3);
        RunPosted();
        Assert.NotNull(loader.Get(3));
        Assert.Equal((3, 1), (_requests, _loaded));
    }
}
