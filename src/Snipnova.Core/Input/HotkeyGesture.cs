namespace Snipnova.Core.Input;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Control = 1,
    Alt = 2,
    Shift = 4,
    Meta = 8,
}

/// <summary>
/// A platform neutral keyboard shortcut. <see cref="Key"/> uses canonical names: "A".."Z", "0".."9",
/// "F1".."F24", "PrintScreen", "Space", "Tab", "Enter", "Insert", "Delete", "Home", "End", "PageUp",
/// "PageDown", "Left", "Right", "Up", "Down", "Pause", "ScrollLock", "Escape", "Backspace", "Plus", "Minus",
/// "BracketLeft", "BracketRight". "Plus" is the key that types '=' and '+', and the numeric keypad's plus.
/// </summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, string Key)
{
    public static readonly HotkeyGesture None = new(HotkeyModifiers.None, string.Empty);

    private static readonly HashSet<string> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "PrintScreen", "Space", "Tab", "Enter", "Insert", "Delete", "Home", "End", "PageUp", "PageDown",
        "Left", "Right", "Up", "Down", "Pause", "ScrollLock", "Escape", "Backspace", "Plus", "Minus", "BracketLeft", "BracketRight",
    };

    public bool IsEmpty => string.IsNullOrEmpty(Key);

    public static bool IsValidKey(string key)
    {
        if (key.Length == 1) return char.IsAsciiLetterUpper(key[0]) || char.IsAsciiDigit(key[0]);
        if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var n)) return n is >= 1 and <= 24;
        return NamedKeys.Contains(key);
    }

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = None;
        if (string.IsNullOrWhiteSpace(text)) return true;

        var modifiers = HotkeyModifiers.None;
        string? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= HotkeyModifiers.Control; break;
                case "alt": modifiers |= HotkeyModifiers.Alt; break;
                case "shift": modifiers |= HotkeyModifiers.Shift; break;
                case "win" or "meta" or "super" or "cmd": modifiers |= HotkeyModifiers.Meta; break;
                default:
                    if (key is not null) return false;
                    key = Canonicalize(raw);
                    break;
            }
        }

        if (key is null || !IsValidKey(key)) return false;
        gesture = new HotkeyGesture(modifiers, key);
        return true;
    }

    public static HotkeyGesture Parse(string? text) =>
        TryParse(text, out var g) ? g : throw new FormatException($"'{text}' is not a valid shortcut.");

    public override string ToString()
    {
        if (IsEmpty) return string.Empty;
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Meta)) parts.Add("Win");
        parts.Add(Key);
        return string.Join('+', parts);
    }

    /// <summary>
    /// The shortcut the way it is shown to the user: symbols instead of key names, and the modifier names of
    /// the platform (<paramref name="mac"/> shows Cmd and Option).
    /// </summary>
    public string ToDisplayString(bool mac = false)
    {
        if (IsEmpty) return string.Empty;
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add(mac ? "Cmd" : "Ctrl");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add(mac ? "Option" : "Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Meta)) parts.Add(mac ? "Ctrl" : OperatingSystem.IsWindows() ? "Win" : "Super");
        parts.Add(Key switch
        {
            "Plus" => "+",
            "Minus" => "-",
            "BracketLeft" => "[",
            "BracketRight" => "]",
            "Escape" => "Esc",
            _ => Key,
        });
        return string.Join('+', parts);
    }

    private static string Canonicalize(string raw)
    {
        switch (raw)
        {
            case "=": return "Plus";
            case "-": return "Minus";
            case "[": return "BracketLeft";
            case "]": return "BracketRight";
        }

        if (raw.Length == 1) return raw.ToUpperInvariant();
        if (raw[0] is 'f' or 'F' && int.TryParse(raw.AsSpan(1), out _)) return raw.ToUpperInvariant();
        if (raw.Equals("PrtSc", StringComparison.OrdinalIgnoreCase) || raw.Equals("Print", StringComparison.OrdinalIgnoreCase))
            return "PrintScreen";
        if (raw.Equals("Esc", StringComparison.OrdinalIgnoreCase)) return "Escape";
        if (raw.Equals("Del", StringComparison.OrdinalIgnoreCase)) return "Delete";
        if (raw.Equals("Return", StringComparison.OrdinalIgnoreCase)) return "Enter";
        return NamedKeys.TryGetValue(raw, out var named) ? named : raw;
    }
}
