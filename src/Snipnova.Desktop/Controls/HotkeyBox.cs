using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Snipnova.Core.Input;

namespace Snipnova.Desktop.Controls;

/// <summary>A button that records a keyboard shortcut: click, then press the combination. Esc cancels, Backspace clears.</summary>
public sealed class HotkeyBox : Button
{
    public static readonly StyledProperty<string> GestureProperty =
        AvaloniaProperty.Register<HotkeyBox, string>(nameof(Gesture), "", defaultBindingMode: BindingMode.TwoWay);

    private bool _recording;

    /// <summary>Raised when recording starts or stops so global shortcuts can be paused meanwhile.</summary>
    public static event Action<bool>? RecordingChanged;

    protected override Type StyleKeyOverride => typeof(Button);

    public string Gesture
    {
        get => GetValue(GestureProperty);
        set => SetValue(GestureProperty, value);
    }

    public HotkeyBox()
    {
        MinWidth = 150;
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center;
        UpdateText();
    }

    public static string? ToCanonicalKey(Key key) => key switch
    {
        >= Key.A and <= Key.Z => key.ToString(),
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.F1 and <= Key.F24 => key.ToString(),
        Key.Snapshot or Key.Print => "PrintScreen",
        Key.Space => "Space",
        Key.Tab => "Tab",
        Key.Insert => "Insert",
        Key.Home => "Home",
        Key.End => "End",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.Left => "Left",
        Key.Right => "Right",
        Key.Up => "Up",
        Key.Down => "Down",
        Key.Pause => "Pause",
        Key.Scroll => "ScrollLock",
        _ => null,
    };

    public static HotkeyGesture? ToGesture(Key key, KeyModifiers modifiers)
    {
        if (ToCanonicalKey(key) is not { } name) return null;
        var m = HotkeyModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Control)) m |= HotkeyModifiers.Control;
        if (modifiers.HasFlag(KeyModifiers.Alt)) m |= HotkeyModifiers.Alt;
        if (modifiers.HasFlag(KeyModifiers.Shift)) m |= HotkeyModifiers.Shift;
        if (modifiers.HasFlag(KeyModifiers.Meta)) m |= HotkeyModifiers.Meta;
        // Plain letters, digits and navigation keys would hijack normal typing system-wide.
        var standalone = name == "PrintScreen" || name is "Pause" or "ScrollLock" || name[0] == 'F' && name.Length > 1;
        return m == HotkeyModifiers.None && !standalone ? null : new HotkeyGesture(m, name);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == GestureProperty) UpdateText();
    }

    protected override void OnClick()
    {
        base.OnClick();
        SetRecording(!_recording);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!_recording)
        {
            base.OnKeyDown(e);
            return;
        }

        e.Handled = true;
        Accept(e.Key, e.KeyModifiers);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        // Windows reports Print Screen only on release.
        if (_recording && e.Key is Key.Snapshot or Key.Print)
        {
            e.Handled = true;
            Accept(e.Key, e.KeyModifiers);
            return;
        }

        base.OnKeyUp(e);
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        SetRecording(false);
    }

    private void Accept(Key key, KeyModifiers modifiers)
    {
        switch (key)
        {
            case Key.Escape:
                SetRecording(false);
                return;
            case Key.Back or Key.Delete when modifiers == KeyModifiers.None:
                Gesture = "";
                SetRecording(false);
                return;
        }

        if (ToGesture(key, modifiers) is not { } gesture) return;
        Gesture = gesture.ToString();
        SetRecording(false);
    }

    private void SetRecording(bool recording)
    {
        if (_recording == recording) return;
        _recording = recording;
        UpdateText();
        RecordingChanged?.Invoke(recording);
    }

    private void UpdateText() =>
        Content = _recording ? "Press shortcut…" : string.IsNullOrEmpty(Gesture) ? "Not set" : Gesture.Replace("+", " + ");
}
