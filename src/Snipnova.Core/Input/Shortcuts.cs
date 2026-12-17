using Snipnova.Core.Editing;

namespace Snipnova.Core.Input;

/// <summary>Where a shortcut applies. A key may mean different things in different contexts.</summary>
public enum ShortcutContext
{
    Global,
    Capture,
    Editing,
    AnnotationSelection,
    RegionAdjustment,
    TextEditing,
    StepCounter,
    PinnedScreenshot,
}

/// <summary>
/// One action that can be triggered from the keyboard. <paramref name="FixedKeys"/> is set for actions that are
/// bound to a family of keys (the arrow keys) and are listed for reference rather than remapped.
/// </summary>
public sealed record ShortcutDefinition(string Id, ShortcutContext Context, string Label, string DefaultGesture, string? FixedKeys = null)
{
    public bool IsFixed => FixedKeys is not null;
}

public static class ShortcutIds
{
    public const string CaptureRectangle = "capture.rectangle";
    public const string CaptureActiveWindow = "capture.activeWindow";
    public const string CaptureApplication = "capture.application";
    public const string CaptureFullscreen = "capture.fullscreen";
    public const string CaptureToggleCopy = "capture.toggleCopy";
    public const string CaptureToggleSave = "capture.toggleSave";
    public const string CaptureSelectAll = "capture.selectAll";

    public const string Confirm = "export.confirm";
    public const string Copy = "export.copy";
    public const string QuickSave = "export.quickSave";
    public const string SaveAs = "export.saveAs";
    public const string CopyAndSave = "export.copyAndSave";
    public const string Pin = "export.pin";
    public const string OpenExternal = "export.openExternal";
    public const string Cancel = "export.cancel";

    public const string ColorPicker = "properties.colorPicker";
    public const string ThicknessUp = "properties.thicknessUp";
    public const string ThicknessDown = "properties.thicknessDown";
    public const string OpacityUp = "properties.opacityUp";
    public const string OpacityDown = "properties.opacityDown";
    public const string TogglePanel = "properties.togglePanel";

    public const string Undo = "history.undo";
    public const string Redo = "history.redo";
    public const string RedoAlternative = "history.redoAlternative";
    public const string ClearAll = "history.clearAll";

    public const string RegionMode = "region.adjust";
    public const string RegionSelectDisplay = "region.selectDisplay";
    public const string ToggleMagnifier = "magnifier.toggle";
    public const string CopyColor = "magnifier.copyColor";

    public const string SelectAll = "selection.selectAll";
    public const string Delete = "selection.delete";
    public const string Duplicate = "selection.duplicate";
    public const string CopyAnnotations = "selection.copy";
    public const string PasteAnnotations = "selection.paste";
    public const string BringForward = "selection.bringForward";
    public const string SendBackward = "selection.sendBackward";
    public const string BringToFront = "selection.bringToFront";
    public const string SendToBack = "selection.sendToBack";
    public const string Deselect = "selection.deselect";

    public const string TextBold = "text.bold";
    public const string TextItalic = "text.italic";
    public const string TextUnderline = "text.underline";
    public const string TextLarger = "text.larger";
    public const string TextSmaller = "text.smaller";
    public const string TextConfirm = "text.confirm";
    public const string TextCancel = "text.cancel";

    public const string StepReset = "step.reset";
    public const string StepIncrease = "step.increase";
    public const string StepDecrease = "step.decrease";

    public const string PinCopy = "pin.copy";
    public const string PinSave = "pin.save";
    public const string PinClose = "pin.close";
    public const string PinOpacityUp = "pin.opacityUp";
    public const string PinOpacityDown = "pin.opacityDown";
}

public static class ShortcutCatalog
{
    public static readonly IReadOnlyList<ShortcutDefinition> All = Build();

    public static string ContextLabel(ShortcutContext context) => context switch
    {
        ShortcutContext.Global => "Global application",
        ShortcutContext.Capture => "Screenshot capture",
        ShortcutContext.Editing => "Screenshot editing",
        ShortcutContext.AnnotationSelection => "Annotation selection",
        ShortcutContext.RegionAdjustment => "Capture-region adjustment",
        ShortcutContext.TextEditing => "Text editing",
        ShortcutContext.StepCounter => "Step counter",
        ShortcutContext.PinnedScreenshot => "Pinned screenshot",
        _ => context.ToString(),
    };

    private static ShortcutDefinition[] Build()
    {
        var list = new List<ShortcutDefinition>(96);
        void Add(string id, ShortcutContext context, string label, string gesture) => list.Add(new(id, context, label, gesture));
        void Fixed(string id, ShortcutContext context, string label, string keys) => list.Add(new(id, context, label, "", keys));

        const ShortcutContext capture = ShortcutContext.Capture;
        Add(ShortcutIds.CaptureRectangle, capture, "Rectangle mode", "R");
        Add(ShortcutIds.CaptureActiveWindow, capture, "Active window mode", "W");
        Add(ShortcutIds.CaptureApplication, capture, "Application window mode", "A");
        Add(ShortcutIds.CaptureFullscreen, capture, "Fullscreen mode", "F");
        Add(ShortcutIds.CaptureToggleCopy, capture, "Toggle copy to clipboard", "C");
        Add(ShortcutIds.CaptureToggleSave, capture, "Toggle save to file", "S");
        Add(ShortcutIds.CaptureSelectAll, capture, "Select the whole desktop", "Ctrl+A");

        const ShortcutContext editing = ShortcutContext.Editing;
        string[] toolKeys = ["V", "M", "P", "L", "A", "R", "Shift+R", "O", "Shift+O", "H", "T", "N", "B", "Shift+B", "I", "G"];
        for (var i = 0; i < EditorToolInfo.All.Length; i++)
        {
            var tool = EditorToolInfo.All[i];
            Add(EditorToolInfo.ShortcutId(tool), editing, EditorToolInfo.Label(tool), toolKeys[i]);
        }

        Add(ShortcutIds.ColorPicker, editing, "Open color picker", "C");
        Add(ShortcutIds.ThicknessUp, editing, "Increase stroke thickness", "Plus");
        Add(ShortcutIds.ThicknessDown, editing, "Decrease stroke thickness", "Minus");
        Add(ShortcutIds.OpacityUp, editing, "Increase opacity", "Shift+Plus");
        Add(ShortcutIds.OpacityDown, editing, "Decrease opacity", "Shift+Minus");
        Add(ShortcutIds.TogglePanel, editing, "Toggle properties panel", "Tab");
        Add(ShortcutIds.Undo, editing, "Undo", "Ctrl+Z");
        Add(ShortcutIds.Redo, editing, "Redo", "Ctrl+Shift+Z");
        Add(ShortcutIds.RedoAlternative, editing, "Redo (alternative)", "Ctrl+Y");
        Add(ShortcutIds.ClearAll, editing, "Clear all annotations", "Ctrl+Shift+Delete");
        Add(ShortcutIds.RegionMode, editing, "Adjust capture region", "S");
        Add(ShortcutIds.ToggleMagnifier, editing, "Toggle magnifier", "Z");
        Add(ShortcutIds.CopyColor, editing, "Copy color under cursor", "Shift+G");
        Add(ShortcutIds.Copy, editing, "Copy screenshot to clipboard", "Ctrl+C");
        Add(ShortcutIds.Confirm, editing, "Copy screenshot and finish", "Enter");
        Add(ShortcutIds.QuickSave, editing, "Quick save", "Ctrl+S");
        Add(ShortcutIds.SaveAs, editing, "Save as", "Ctrl+Shift+S");
        Add(ShortcutIds.CopyAndSave, editing, "Copy and save", "Ctrl+Alt+S");
        Add(ShortcutIds.Pin, editing, "Pin screenshot", "F2");
        Add(ShortcutIds.OpenExternal, editing, "Open with external application", "Ctrl+O");
        Add(ShortcutIds.Cancel, editing, "Cancel capture", "Escape");

        const ShortcutContext selection = ShortcutContext.AnnotationSelection;
        Add(ShortcutIds.SelectAll, selection, "Select all annotations", "Ctrl+A");
        Add(ShortcutIds.Delete, selection, "Delete selected annotations", "Delete");
        Add(ShortcutIds.Duplicate, selection, "Duplicate selected annotations", "Ctrl+D");
        Add(ShortcutIds.CopyAnnotations, selection, "Copy selected annotations", "Ctrl+Shift+C");
        Add(ShortcutIds.PasteAnnotations, selection, "Paste annotations", "Ctrl+V");
        Add(ShortcutIds.BringForward, selection, "Bring forward", "Ctrl+BracketRight");
        Add(ShortcutIds.SendBackward, selection, "Send backward", "Ctrl+BracketLeft");
        Add(ShortcutIds.BringToFront, selection, "Bring to front", "Ctrl+Shift+BracketRight");
        Add(ShortcutIds.SendToBack, selection, "Send to back", "Ctrl+Shift+BracketLeft");
        Add(ShortcutIds.Deselect, selection, "Deselect annotations", "Escape");
        Fixed("selection.move", selection, "Move annotation", "Arrow keys");
        Fixed("selection.moveFast", selection, "Move annotation by 10 pixels", "Shift+Arrow keys");
        Fixed("selection.toggle", selection, "Add or remove annotation from selection", "Shift+Click");

        const ShortcutContext region = ShortcutContext.RegionAdjustment;
        Add(ShortcutIds.RegionSelectDisplay, region, "Select entire captured display", "Ctrl+Shift+A");
        Fixed("region.move", region, "Move capture region by 1 pixel", "Arrow keys");
        Fixed("region.moveFast", region, "Move capture region by 10 pixels", "Shift+Arrow keys");
        Fixed("region.resize", region, "Resize capture region by 1 pixel", "Ctrl+Arrow keys");
        Fixed("region.resizeFast", region, "Resize capture region by 10 pixels", "Ctrl+Shift+Arrow keys");

        const ShortcutContext text = ShortcutContext.TextEditing;
        Add(ShortcutIds.TextBold, text, "Bold", "Ctrl+B");
        Add(ShortcutIds.TextItalic, text, "Italic", "Ctrl+I");
        Add(ShortcutIds.TextUnderline, text, "Underline", "Ctrl+U");
        Add(ShortcutIds.TextLarger, text, "Increase font size", "Ctrl+Plus");
        Add(ShortcutIds.TextSmaller, text, "Decrease font size", "Ctrl+Minus");
        Add(ShortcutIds.TextConfirm, text, "Confirm text editing", "Ctrl+Enter");
        Add(ShortcutIds.TextCancel, text, "Cancel text editing", "Escape");

        const ShortcutContext step = ShortcutContext.StepCounter;
        Add(ShortcutIds.StepReset, step, "Reset counter", "Shift+N");
        Add(ShortcutIds.StepIncrease, step, "Increase next number", "Ctrl+Up");
        Add(ShortcutIds.StepDecrease, step, "Decrease next number", "Ctrl+Down");

        const ShortcutContext pin = ShortcutContext.PinnedScreenshot;
        Add(ShortcutIds.PinCopy, pin, "Copy image", "Ctrl+C");
        Add(ShortcutIds.PinSave, pin, "Save image", "Ctrl+S");
        Add(ShortcutIds.PinClose, pin, "Close pinned screenshot", "Escape");
        Add(ShortcutIds.PinOpacityUp, pin, "Increase opacity", "Plus");
        Add(ShortcutIds.PinOpacityDown, pin, "Decrease opacity", "Minus");
        return [.. list];
    }
}

public readonly record struct ShortcutConflict(ShortcutDefinition Other);

/// <summary>
/// The single place that knows which key does what inside Snipnova. Shortcuts are resolved against the contexts
/// that are active at the moment of the key press, so the same key can select a tool while drawing, type a
/// letter while editing text and do nothing at all elsewhere. Nothing here is registered with the operating
/// system: only the global capture shortcuts in <see cref="Settings.ShortcutSettings"/> are.
/// </summary>
public sealed class ShortcutManager
{
    private readonly Dictionary<string, ShortcutDefinition> _definitions;
    private readonly Dictionary<string, HotkeyGesture> _gestures = [];
    private readonly Dictionary<(ShortcutContext, HotkeyGesture), string> _lookup = [];
    private readonly Dictionary<string, string> _overrides;

    /// <param name="overrides">The user's changes, keyed by shortcut id; the dictionary is updated in place.</param>
    public ShortcutManager(Dictionary<string, string>? overrides = null, IReadOnlyList<ShortcutDefinition>? definitions = null)
    {
        Definitions = definitions ?? ShortcutCatalog.All;
        _definitions = Definitions.ToDictionary(d => d.Id);
        _overrides = overrides ?? [];
        Rebuild();
    }

    public IReadOnlyList<ShortcutDefinition> Definitions { get; }

    public event Action? Changed;

    public HotkeyGesture Gesture(string id) => _gestures.TryGetValue(id, out var gesture) ? gesture : HotkeyGesture.None;

    public bool IsCustomized(string id) => _overrides.ContainsKey(id);

    /// <summary>The shortcut for display, for example in a tooltip. Empty when the action has none.</summary>
    public string Display(string id, bool mac = false) =>
        _definitions.TryGetValue(id, out var d) && d.IsFixed ? d.FixedKeys! : Gesture(id).ToDisplayString(mac);

    /// <summary>"Arrow (A)", or just the label when the action has no shortcut.</summary>
    public string Describe(string label, string id)
    {
        var keys = Display(id);
        return keys.Length == 0 ? label : $"{label} ({keys})";
    }

    /// <summary>
    /// Finds the action a key press triggers. <paramref name="contexts"/> lists the active contexts, the most
    /// specific first; the first context that binds the key wins.
    /// </summary>
    public string? Resolve(HotkeyGesture gesture, ReadOnlySpan<ShortcutContext> contexts)
    {
        if (gesture.IsEmpty) return null;
        foreach (var context in contexts)
            if (_lookup.TryGetValue((context, gesture), out var id)) return id;
        return null;
    }

    /// <summary>The action in the same context that already uses the shortcut, or null.</summary>
    public ShortcutConflict? FindConflict(string id, HotkeyGesture gesture)
    {
        if (gesture.IsEmpty || !_definitions.TryGetValue(id, out var definition)) return null;
        return _lookup.TryGetValue((definition.Context, gesture), out var other) && other != id
            ? new ShortcutConflict(_definitions[other])
            : null;
    }

    /// <summary>
    /// Assigns a shortcut. An empty gesture removes it. Refused, returning the action in the way, when another
    /// action in the same context already uses the shortcut.
    /// </summary>
    public ShortcutConflict? Set(string id, HotkeyGesture gesture)
    {
        if (!_definitions.TryGetValue(id, out var definition) || definition.IsFixed) return null;
        if (FindConflict(id, gesture) is { } conflict) return conflict;

        var text = gesture.ToString();
        if (text == Normalize(definition.DefaultGesture)) _overrides.Remove(id);
        else _overrides[id] = text;
        Rebuild();
        Changed?.Invoke();
        return null;
    }

    public void Remove(string id) => Set(id, HotkeyGesture.None);

    /// <summary>
    /// Puts one shortcut back to its default. When another action has taken that key in the meantime the
    /// default cannot be restored without breaking it, and the conflict is returned instead.
    /// </summary>
    public ShortcutConflict? Reset(string id)
    {
        if (!_definitions.TryGetValue(id, out var definition) || definition.IsFixed) return null;
        return Set(id, HotkeyGesture.TryParse(definition.DefaultGesture, out var gesture) ? gesture : HotkeyGesture.None);
    }

    public void ResetAll()
    {
        if (_overrides.Count == 0) return;
        _overrides.Clear();
        Rebuild();
        Changed?.Invoke();
    }

    /// <summary>Definitions whose label or shortcut contains the search text.</summary>
    public IEnumerable<ShortcutDefinition> Search(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return Definitions;
        var needle = text.Trim();
        var compact = needle.Replace(" ", "");
        return Definitions.Where(d =>
            d.Label.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            Display(d.Id).Contains(compact, StringComparison.OrdinalIgnoreCase) ||
            Gesture(d.Id).ToString().Contains(compact, StringComparison.OrdinalIgnoreCase));
    }

    private static string Normalize(string gesture) => HotkeyGesture.TryParse(gesture, out var g) ? g.ToString() : "";

    private void Rebuild()
    {
        _gestures.Clear();
        _lookup.Clear();
        // Customized shortcuts are placed first: when a hand edited settings file assigns a key that a default
        // also uses, the user's choice is the one that keeps working.
        foreach (var customized in new[] { true, false })
        {
            foreach (var definition in Definitions)
            {
                if (definition.IsFixed || _overrides.ContainsKey(definition.Id) != customized) continue;
                var text = customized ? _overrides[definition.Id] : definition.DefaultGesture;
                if (!HotkeyGesture.TryParse(text, out var gesture) || gesture.IsEmpty) continue;
                if (!_lookup.TryAdd((definition.Context, gesture), definition.Id)) continue;
                _gestures[definition.Id] = gesture;
            }
        }
    }
}
