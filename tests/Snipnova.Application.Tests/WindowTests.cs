using Snipnova.Application.Windows;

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
