using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Input;
using Snipnova.Core.Selection;
using Snipnova.Core.Settings;

namespace Snipnova.Application.Editing;

[Flags]
public enum PointerModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
}

public enum EditorExportAction
{
    /// <summary>Finish the capture with the output targets chosen in the settings (Enter).</summary>
    Confirm,
    Copy,
    QuickSave,
    SaveAs,
    CopyAndSave,
    Pin,
    OpenExternal,
}

public enum EditorCursor
{
    Arrow,
    Cross,
    Move,
    SizeHorizontal,
    SizeVertical,
    SizeDiagonalDown,
    SizeDiagonalUp,
    Hand,
    Text,
}

/// <summary>What the pointer is doing between press and release.</summary>
public enum EditorInteraction
{
    None,
    Drawing,
    Marquee,
    Moving,
    Resizing,
    Rotating,
    Region,
}

public sealed partial class ToolItemViewModel(EditorTool tool, string toolTip, bool separatorBefore) : ObservableObject
{
    public EditorTool Tool { get; } = tool;
    public string ToolTip { get; } = toolTip;
    public bool SeparatorBefore { get; } = separatorBefore;
    public string IconKey { get; } = "IconTool" + tool;
    /// <summary>Filled shapes are told apart from their outlined siblings by a filled icon.</summary>
    public bool IsSolidIcon { get; } = tool is EditorTool.FilledRectangle or EditorTool.FilledEllipse;
    [ObservableProperty] private bool _isActive;
}

/// <summary>
/// The screenshot editor of one capture session: tools, annotations, selection, history and text editing.
/// It only decides what happens; drawing is done by the views and the renderer, and the screenshot itself is
/// never modified. All coordinates are frame pixels.
/// </summary>
public sealed partial class ScreenshotEditorViewModel : ObservableObject
{
    private const double PasteOffset = 12;

    /// <summary>Annotations copied with Ctrl+Shift+C; kept for the lifetime of the process so they can be pasted into the next capture.</summary>
    private static Annotation[] s_clipboard = [];

    private readonly CapturedFrame _frame;
    private readonly EditorSettings _settings;
    private readonly ITextMeasurer _measurer;
    private readonly Func<ScreenRect, ScreenRect> _displayOf;

    private PointD _dragStart;
    private Annotation[] _dragOriginals = [];
    private AnnotationHandle _dragHandle;
    private bool _dragMoved;
    private bool _marqueeAdditive;
    private EditorTool _previousTool = EditorTool.Select;
    private TextAnnotation? _textOriginal;
    private bool _loadingText;
    private int _pasteCount;

    public ScreenshotEditorViewModel(
        CapturedFrame frame, SelectionEditor region, AppSettings settings, ShortcutManager shortcuts, ITextMeasurer measurer,
        Func<IReadOnlyList<string>> fontFamilies, Func<ScreenRect, ScreenRect>? displayOf = null)
    {
        _frame = frame;
        _settings = settings.Editor;
        _measurer = measurer;
        _displayOf = displayOf ?? (_ => frame.FrameBounds);
        Shortcuts = shortcuts;

        Document = new EditorDocument(region) { NextStep = _settings.StepStartNumber };
        History = new UndoRedoService(Document);
        Selection = new AnnotationSelectionService(Document.Annotations);
        Drawing = new DrawingToolController();
        ToolProperties = new ToolPropertiesService(_settings);
        Properties = new ToolPropertiesViewModel(_settings, fontFamilies, ChangeProperties);
        Properties.EyedropperRequested += () => SetTool(EditorTool.Eyedropper);
        Properties.NextStepEdited += OnNextStepEdited;

        Tools = BuildTools();
        _isPanelVisible = _settings.ShowPropertiesPanel;
        _activeTool = _settings.RememberLastTool ? _settings.LastTool : _settings.DefaultTool;
        if (_activeTool == EditorTool.Eyedropper) _activeTool = EditorTool.Select;
        UpdateToolItems();

        History.Changed += () =>
        {
            CanUndo = History.CanUndo;
            CanRedo = History.CanRedo;
        };
        Selection.Changed += () =>
        {
            History.SealMerge();
            RefreshProperties();
        };
        RefreshProperties();
    }

    public EditorDocument Document { get; }
    public UndoRedoService History { get; }
    public AnnotationSelectionService Selection { get; }
    public DrawingToolController Drawing { get; }
    public ToolPropertiesService ToolProperties { get; }
    public ToolPropertiesViewModel Properties { get; }
    public ShortcutManager Shortcuts { get; }
    public IReadOnlyList<ToolItemViewModel> Tools { get; }
    public EditorSettings Settings => _settings;

    /// <summary>Raised whenever something the overlay draws has changed.</summary>
    public event Action? VisualChanged;
    public event Action<EditorExportAction>? ExportRequested;
    public event Action? CancelRequested;
    public event Action<string>? ShortcutPassthrough;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPanel))] private EditorTool _activeTool;
    [ObservableProperty] private bool _isRegionMode;
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _canRedo;
    [ObservableProperty] private bool _isTextEditing;
    [ObservableProperty] private string _textEditText = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowPanel))] private bool _isPanelVisible;
    [ObservableProperty] private EditorCursor _cursor;
    [ObservableProperty] private TextAnnotation? _textDraft;

    /// <summary>Tolerance, in frame pixels, for grabbing handles; set by the view from the display scaling.</summary>
    public double HandleTolerance { get; set; } = 8;
    public double RotateHandleOffset => HandleTolerance * 3;

    public EditorInteraction Interaction { get; private set; }
    /// <summary>The selection rectangle being dragged with the selection tool, if any.</summary>
    public RectD? Marquee { get; private set; }
    public PointD Pointer { get; private set; }
    /// <summary>True when settings (tool properties, recent colours, last tool) changed and should be saved.</summary>
    public bool SettingsDirty { get; private set; }
    public bool ShowPanel => IsPanelVisible && Properties.HasAny;
    /// <summary>The id of the text annotation that is being edited in place and therefore not drawn.</summary>
    public Guid? HiddenAnnotation => IsTextEditing ? _textOriginal?.Id : null;
    public bool WantsMagnifier => ActiveTool == EditorTool.Eyedropper || (IsRegionMode && Interaction == EditorInteraction.Region);

    public string UndoToolTip => Shortcuts.Describe("Undo", ShortcutIds.Undo);
    public string RedoToolTip => Shortcuts.Describe("Redo", ShortcutIds.Redo);
    public string RegionToolTip => Shortcuts.Describe("Adjust capture region", ShortcutIds.RegionMode);
    public string CopyToolTip => Shortcuts.Describe("Copy to clipboard", ShortcutIds.Copy);
    public string SaveToolTip => Shortcuts.Describe("Quick save", ShortcutIds.QuickSave);
    public string SaveAsToolTip => Shortcuts.Describe("Save as", ShortcutIds.SaveAs);
    public string CopyAndSaveToolTip => Shortcuts.Describe("Copy and save", ShortcutIds.CopyAndSave);
    public string PinToolTip => Shortcuts.Describe("Pin screenshot", ShortcutIds.Pin);
    public string OpenExternalToolTip => Shortcuts.Describe("Open with external application", ShortcutIds.OpenExternal);
    public string CancelToolTip => Shortcuts.Describe("Cancel capture", ShortcutIds.Cancel);
    public string ConfirmToolTip => Shortcuts.Describe("Copy and finish", ShortcutIds.Confirm);

    // ----- Commands for the toolbar -------------------------------------------------------------------------

    [RelayCommand]
    public void SetTool(EditorTool tool)
    {
        CommitText();
        CancelInteraction();
        if (tool == EditorTool.Eyedropper && ActiveTool != EditorTool.Eyedropper) _previousTool = ActiveTool;
        IsRegionMode = false;
        if (tool != EditorTool.Select && tool != EditorTool.Eyedropper) Selection.Clear();
        ActiveTool = tool;
        if (tool != EditorTool.Eyedropper && _settings.LastTool != tool)
        {
            _settings.LastTool = tool;
            SettingsDirty = true;
        }

        UpdateToolItems();
        RefreshProperties();
        UpdateCursor(Pointer);
        Invalidate();
    }

    [RelayCommand]
    public void Undo()
    {
        CommitText();
        if (History.Undo()) AfterHistoryMove();
    }

    [RelayCommand]
    public void Redo()
    {
        CommitText();
        if (History.Redo()) AfterHistoryMove();
    }

    [RelayCommand]
    public void ToggleRegionMode()
    {
        CommitText();
        CancelInteraction();
        IsRegionMode = !IsRegionMode;
        UpdateCursor(Pointer);
        Invalidate();
    }

    [RelayCommand]
    public void Export(EditorExportAction action)
    {
        CommitText();
        CancelInteraction();
        ExportRequested?.Invoke(action);
    }

    [RelayCommand] private void Cancel() => CancelRequested?.Invoke();

    // ----- Editing operations -------------------------------------------------------------------------------

    public void ClearAll()
    {
        CommitText();
        Selection.Clear();
        History.Run("Clear all annotations", Document.Annotations.Clear);
        Invalidate();
    }

    public void DeleteSelection()
    {
        if (Selection.IsEmpty) return;
        var ids = Selection.Ids.ToHashSet();
        int[] steps = [.. Selection.Items().OfType<StepAnnotation>().Select(s => s.Number)];
        Selection.Clear();
        History.Run("Delete", () =>
        {
            Document.Annotations.Remove(ids);
            if (_settings.RenumberStepsOnDelete) Document.NextStep = StepCounter.Renumber(Document.Annotations, steps, Document.NextStep);
        });
        RefreshProperties();
        Invalidate();
    }

    public void DuplicateSelection() => AddCopies(Selection.Items(), PasteOffset, "Duplicate");

    public void CopySelection()
    {
        if (Selection.IsEmpty) return;
        s_clipboard = [.. Selection.Items()];
        _pasteCount = 0;
    }

    public void Paste()
    {
        if (s_clipboard.Length == 0) return;
        _pasteCount++;
        SetToolQuietly(EditorTool.Select);
        AddCopies(s_clipboard, PasteOffset * _pasteCount, "Paste");
    }

    public void SelectAll()
    {
        SetToolQuietly(EditorTool.Select);
        Selection.SelectAll();
        Invalidate();
    }

    public void Reorder(string shortcutId)
    {
        if (Selection.IsEmpty) return;
        var ids = Selection.Ids;
        var annotations = Document.Annotations;
        switch (shortcutId)
        {
            case ShortcutIds.BringForward: History.Run("Bring forward", () => annotations.BringForward(ids)); break;
            case ShortcutIds.SendBackward: History.Run("Send backward", () => annotations.SendBackward(ids)); break;
            case ShortcutIds.BringToFront: History.Run("Bring to front", () => annotations.BringToFront(ids)); break;
            case ShortcutIds.SendToBack: History.Run("Send to back", () => annotations.SendToBack(ids)); break;
        }

        Invalidate();
    }

    /// <summary>Moves the selected annotations, or in region mode and with the move tool the capture region, with the arrow keys.</summary>
    public bool Nudge(int dx, int dy, PointerModifiers modifiers)
    {
        if (IsTextEditing || Interaction != EditorInteraction.None) return false;
        var step = modifiers.HasFlag(PointerModifiers.Shift) ? 10 : 1;
        // The move tool only moves: Ctrl+arrows, which resize in region mode, mean nothing to it.
        if (IsRegionMode || (ActiveTool == EditorTool.MoveRegion && !modifiers.HasFlag(PointerModifiers.Control)))
        {
            var resize = IsRegionMode && modifiers.HasFlag(PointerModifiers.Control);
            History.Run(resize ? "Resize capture region" : "Move capture region", () =>
            {
                if (resize) Document.RegionEditor.Resize(dx * step, dy * step);
                else Document.RegionEditor.Nudge(dx * step, dy * step);
            }, resize ? "region.resize" : "region.move");
            Invalidate();
            return true;
        }

        if (Selection.IsEmpty || modifiers.HasFlag(PointerModifiers.Control)) return false;
        History.Run("Move", () =>
        {
            foreach (var annotation in Selection.Items()) Document.Annotations.Replace(annotation.Move(dx * step, dy * step));
        }, "nudge");
        Invalidate();
        return true;
    }

    /// <summary>The mouse wheel changes the size property of the active drawing tool. Returns false when no such tool is active.</summary>
    public bool OnWheel(double delta)
    {
        if (delta == 0 || IsTextEditing || Interaction != EditorInteraction.None) return false;
        if (ActiveTool is EditorTool.Select or EditorTool.Eyedropper || IsRegionMode) return false;
        return AdjustSize(delta > 0 ? 1 : -1);
    }

    // ----- Keyboard -----------------------------------------------------------------------------------------

    /// <summary>
    /// Handles a key press. Returns false when the key means nothing in the current context, so that it can
    /// reach a focused text box.
    /// </summary>
    public bool HandleKey(HotkeyGesture gesture)
    {
        var arrow = gesture.Key switch
        {
            "Left" => (-1, 0),
            "Right" => (1, 0),
            "Up" => (0, -1),
            "Down" => (0, 1),
            _ => (0, 0),
        };
        var modifiers = PointerModifiers.None;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Shift)) modifiers |= PointerModifiers.Shift;
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Control)) modifiers |= PointerModifiers.Control;
        var isArrow = arrow != (0, 0) && !gesture.Modifiers.HasFlag(HotkeyModifiers.Alt);

        // In region mode every arrow combination belongs to the capture region.
        if (isArrow && IsRegionMode && !IsTextEditing) return Nudge(arrow.Item1, arrow.Item2, modifiers);

        Span<ShortcutContext> contexts = stackalloc ShortcutContext[4];
        var id = Shortcuts.Resolve(gesture, contexts[..ActiveContexts(contexts)]);
        if (id is not null) return Execute(id);
        return isArrow && Nudge(arrow.Item1, arrow.Item2, modifiers);
    }

    /// <summary>The shortcut contexts that apply right now, the most specific first.</summary>
    public int ActiveContexts(Span<ShortcutContext> contexts)
    {
        // While text is being typed, letters are text: only the text shortcuts stay active.
        if (IsTextEditing)
        {
            contexts[0] = ShortcutContext.TextEditing;
            return 1;
        }

        var count = 0;
        if (IsRegionMode) contexts[count++] = ShortcutContext.RegionAdjustment;
        if (ActiveTool == EditorTool.StepCounter) contexts[count++] = ShortcutContext.StepCounter;
        contexts[count++] = ShortcutContext.AnnotationSelection;
        contexts[count++] = ShortcutContext.Editing;
        return count;
    }

    public bool Execute(string id)
    {
        if (id.StartsWith("tool.", StringComparison.Ordinal) && Enum.TryParse<EditorTool>(id.AsSpan(5), out var tool))
        {
            SetTool(tool);
            return true;
        }

        switch (id)
        {
            case ShortcutIds.Cancel or ShortcutIds.Deselect or ShortcutIds.TextCancel: HandleEscape(); break;
            case ShortcutIds.Confirm: Export(EditorExportAction.Confirm); break;
            case ShortcutIds.Copy: Export(EditorExportAction.Copy); break;
            case ShortcutIds.QuickSave: Export(EditorExportAction.QuickSave); break;
            case ShortcutIds.SaveAs: Export(EditorExportAction.SaveAs); break;
            case ShortcutIds.CopyAndSave: Export(EditorExportAction.CopyAndSave); break;
            case ShortcutIds.Pin: Export(EditorExportAction.Pin); break;
            case ShortcutIds.OpenExternal: Export(EditorExportAction.OpenExternal); break;

            case ShortcutIds.Undo: Undo(); break;
            case ShortcutIds.Redo or ShortcutIds.RedoAlternative: Redo(); break;
            case ShortcutIds.ClearAll: ClearAll(); break;
            case ShortcutIds.RegionMode: ToggleRegionMode(); break;
            case ShortcutIds.RegionSelectDisplay:
                History.Run("Select display", () => Document.RegionEditor.Set(_displayOf(Document.Region)));
                Invalidate();
                break;

            case ShortcutIds.ColorPicker:
                if (!Properties.HasColor) break;
                IsPanelVisible = true;
                Properties.TogglePickerCommand.Execute("primary");
                break;
            case ShortcutIds.TogglePanel:
                IsPanelVisible = !IsPanelVisible;
                _settings.ShowPropertiesPanel = IsPanelVisible;
                SettingsDirty = true;
                break;
            case ShortcutIds.ThicknessUp: AdjustSize(1); break;
            case ShortcutIds.ThicknessDown: AdjustSize(-1); break;
            case ShortcutIds.OpacityUp: AdjustOpacity(0.1); break;
            case ShortcutIds.OpacityDown: AdjustOpacity(-0.1); break;

            case ShortcutIds.SelectAll: SelectAll(); break;
            case ShortcutIds.Delete: DeleteSelection(); break;
            case ShortcutIds.Duplicate: DuplicateSelection(); break;
            case ShortcutIds.CopyAnnotations: CopySelection(); break;
            case ShortcutIds.PasteAnnotations: Paste(); break;
            case ShortcutIds.BringForward or ShortcutIds.SendBackward or ShortcutIds.BringToFront or ShortcutIds.SendToBack: Reorder(id); break;

            case ShortcutIds.TextBold: Properties.Bold = !Properties.Bold; break;
            case ShortcutIds.TextItalic: Properties.Italic = !Properties.Italic; break;
            case ShortcutIds.TextUnderline: Properties.Underline = !Properties.Underline; break;
            case ShortcutIds.TextLarger: Properties.FontSize = Math.Min(ToolLimits.MaxFontSize, Properties.FontSize + 2); break;
            case ShortcutIds.TextSmaller: Properties.FontSize = Math.Max(ToolLimits.MinFontSize, Properties.FontSize - 2); break;
            case ShortcutIds.TextConfirm: CommitText(); break;

            case ShortcutIds.StepReset: SetNextStep(_settings.StepStartNumber, "Reset counter"); break;
            case ShortcutIds.StepIncrease: SetNextStep(Document.NextStep + 1, "Change next number", "step.next"); break;
            case ShortcutIds.StepDecrease: SetNextStep(Document.NextStep - 1, "Change next number", "step.next"); break;

            default:
                // Shortcuts the session owns (magnifier, colour under the cursor) are handed on.
                ShortcutPassthrough?.Invoke(id);
                break;
        }

        return true;
    }

    /// <summary>
    /// Escape undoes the most local thing first: a drawing in progress, then a text edit, an open popup, the
    /// selection, a temporary mode, and only when none of these is active the capture itself.
    /// </summary>
    public void HandleEscape()
    {
        if (Interaction != EditorInteraction.None)
        {
            CancelInteraction();
            Invalidate();
        }
        else if (IsTextEditing) CancelText();
        else if (Properties.IsPickerOpen) Properties.IsPickerOpen = false;
        else if (Selection.Clear()) Invalidate();
        else if (IsRegionMode) ToggleRegionMode();
        else if (ActiveTool == EditorTool.Eyedropper) SetTool(_previousTool);
        else CancelRequested?.Invoke();
    }

    // ----- Pointer ------------------------------------------------------------------------------------------

    public void OnPointerPressed(PointD p, PointerModifiers modifiers, int clickCount = 1)
    {
        Pointer = p;
        if (Interaction != EditorInteraction.None) return;
        Properties.IsPickerOpen = false;
        var shift = modifiers.HasFlag(PointerModifiers.Shift);

        if (IsRegionMode)
        {
            CommitText();
            BeginRegionDrag(p, allowCreate: true);
            return;
        }

        switch (ActiveTool)
        {
            case EditorTool.Select:
                CommitText();
                PressSelect(p, shift, clickCount);
                break;
            case EditorTool.MoveRegion:
                CommitText();
                BeginRegionMove(p);
                break;
            case EditorTool.Text:
                PressText(p);
                break;
            case EditorTool.StepCounter:
                AddStep(p);
                break;
            case EditorTool.Eyedropper:
                PickColorAt(p);
                break;
            default:
                var properties = ToolProperties.Get(ActiveTool);
                Drawing.Begin(ActiveTool, p, properties);
                Interaction = EditorInteraction.Drawing;
                break;
        }

        Invalidate();
    }

    public void OnPointerMoved(PointD p, PointerModifiers modifiers)
    {
        Pointer = p;
        var shift = modifiers.HasFlag(PointerModifiers.Shift);
        var alt = modifiers.HasFlag(PointerModifiers.Alt);
        switch (Interaction)
        {
            case EditorInteraction.None:
                UpdateCursor(p);
                if (WantsMagnifier) Invalidate();
                return;
            case EditorInteraction.Drawing:
                Drawing.Update(p, shift, alt);
                break;
            case EditorInteraction.Marquee:
                Marquee = RectD.FromPoints(_dragStart, p);
                break;
            case EditorInteraction.Moving:
                var dx = p.X - _dragStart.X;
                var dy = p.Y - _dragStart.Y;
                if (!_dragMoved && Math.Abs(dx) < 2 && Math.Abs(dy) < 2) return;
                _dragMoved = true;
                foreach (var original in _dragOriginals) Document.Annotations.Replace(original.Move(dx, dy));
                break;
            case EditorInteraction.Resizing:
                _dragMoved = true;
                Document.Annotations.Replace(Normalize(AnnotationTransforms.Resize(_dragOriginals[0], _dragHandle, p, shift, alt)));
                RefreshProperties();
                break;
            case EditorInteraction.Rotating:
                _dragMoved = true;
                Document.Annotations.Replace(AnnotationTransforms.Rotate(_dragOriginals[0], p, shift));
                break;
            case EditorInteraction.Region:
                Document.RegionEditor.Update(ToPixel(p));
                break;
        }

        Invalidate();
    }

    public void OnPointerReleased(PointD p, PointerModifiers modifiers)
    {
        Pointer = p;
        switch (Interaction)
        {
            case EditorInteraction.None:
                return;
            case EditorInteraction.Drawing:
                Drawing.Update(p, modifiers.HasFlag(PointerModifiers.Shift), modifiers.HasFlag(PointerModifiers.Alt));
                if (Drawing.Complete() is { } created)
                {
                    History.Run("Add " + EditorToolInfo.Label(ActiveTool).ToLowerInvariant(), () => Document.Annotations.Add(created));
                    if (EditorToolInfo.Properties(ActiveTool).HasFlag(ToolPropertyFlags.Color)) RememberColor(ToolProperties.Get(ActiveTool).Color);
                }

                break;
            case EditorInteraction.Marquee:
                var rect = RectD.FromPoints(_dragStart, p);
                if (rect.Width >= 2 || rect.Height >= 2)
                    Selection.SelectMany(AnnotationHitTestService.InRect(Document.Annotations.Snapshot(), rect).Select(a => a.Id), _marqueeAdditive);
                Marquee = null;
                break;
            case EditorInteraction.Moving:
                if (_dragMoved) History.CommitInteractive("Move");
                else History.CancelInteractive();
                break;
            case EditorInteraction.Resizing:
                History.CommitInteractive("Resize");
                break;
            case EditorInteraction.Rotating:
                History.CommitInteractive("Rotate");
                break;
            case EditorInteraction.Region:
                var region = Document.RegionEditor;
                region.Update(ToPixel(p));
                region.End();
                // A plain click must not replace the region with a few stray pixels.
                if (region.Selection.Width < 3 || region.Selection.Height < 3) History.CancelInteractive();
                else History.CommitInteractive("Change capture region");
                break;
        }

        Interaction = EditorInteraction.None;
        _dragOriginals = [];
        UpdateCursor(p);
        Invalidate();
    }

    // ----- Text ---------------------------------------------------------------------------------------------

    /// <summary>Starts typing a new text at the point, or editing <paramref name="existing"/> in place.</summary>
    public void BeginText(PointD at, TextAnnotation? existing = null)
    {
        CommitText();
        Selection.Clear();
        _textOriginal = existing;
        var p = ToolProperties.Get(EditorTool.Text);
        TextDraft = existing ?? (TextAnnotation)Normalize(new TextAnnotation
        {
            Position = at, StrokeColor = p.Color, FillColor = p.SecondaryColor, Opacity = p.Opacity, FontFamily = p.FontFamily,
            FontSize = p.FontSize, Bold = p.Bold, Italic = p.Italic, Underline = p.Underline, Alignment = p.Alignment,
        });
        _loadingText = true;
        TextEditText = TextDraft.Text;
        _loadingText = false;
        IsTextEditing = true;
        RefreshProperties();
        Invalidate();
    }

    /// <summary>Ends text editing and keeps the result. An emptied text removes its annotation.</summary>
    public void CommitText()
    {
        if (!IsTextEditing || TextDraft is not { } draft) return;
        var original = _textOriginal;
        EndText();

        var text = draft.Text.TrimEnd();
        if (text.Trim().Length == 0)
        {
            if (original is not null) History.Run("Delete text", () => Document.Annotations.Remove(new HashSet<Guid> { original.Id }));
        }
        else
        {
            var result = Normalize(draft with { Text = text });
            if (original is null) History.Run("Add text", () => Document.Annotations.Add(result));
            else History.Run("Edit text", () => Document.Annotations.Replace(result));
            RememberColor(draft.StrokeColor);
        }

        RefreshProperties();
        Invalidate();
    }

    public void CancelText()
    {
        if (!IsTextEditing) return;
        EndText();
        RefreshProperties();
        Invalidate();
    }

    partial void OnTextEditTextChanged(string value)
    {
        if (_loadingText || TextDraft is not { } draft) return;
        TextDraft = (TextAnnotation)Normalize(draft with { Text = value ?? "" });
    }

    // ----- Colours ------------------------------------------------------------------------------------------

    /// <summary>The colour of the screenshot at the given frame pixel.</summary>
    public Rgba ColorAt(ScreenPoint p)
    {
        var (r, g, b) = _frame.Pixels.GetPixel(p.X, p.Y);
        return new Rgba(r, g, b);
    }

    /// <summary>Clears the dirty flag once the settings were saved.</summary>
    public void MarkSettingsSaved() => SettingsDirty = false;

    // ----- Internals ----------------------------------------------------------------------------------------

    private IReadOnlyList<ToolItemViewModel> BuildTools()
    {
        var items = new List<ToolItemViewModel>(_settings.VisibleTools.Count);
        ToolGroup? previous = null;
        foreach (var tool in _settings.VisibleTools)
        {
            var group = EditorToolInfo.Group(tool);
            items.Add(new ToolItemViewModel(
                tool, Shortcuts.Describe(EditorToolInfo.Label(tool), EditorToolInfo.ShortcutId(tool)), previous is not null && previous != group));
            previous = group;
        }

        return items;
    }

    private void UpdateToolItems()
    {
        foreach (var item in Tools) item.IsActive = item.Tool == ActiveTool && !IsRegionMode;
    }

    partial void OnIsRegionModeChanged(bool value) => UpdateToolItems();

    /// <summary>Switches the tool without the side effects of a deliberate tool change (clearing the selection, remembering the tool).</summary>
    private void SetToolQuietly(EditorTool tool)
    {
        if (ActiveTool == tool && !IsRegionMode) return;
        CommitText();
        IsRegionMode = false;
        ActiveTool = tool;
        UpdateToolItems();
    }

    private void PressSelect(PointD p, bool shift, int clickCount)
    {
        var annotations = Document.Annotations.Snapshot();
        var tolerance = HandleTolerance;

        // The handles of a single selected annotation come first: they may lie outside of it.
        if (Selection.Single is { } single)
        {
            var handle = AnnotationHitTestService.HandleAt(single, p, tolerance, RotateHandleOffset);
            if (handle is not (AnnotationHandle.None or AnnotationHandle.Body))
            {
                _dragOriginals = [single];
                _dragHandle = handle;
                _dragStart = p;
                _dragMoved = false;
                History.BeginInteractive();
                Interaction = handle == AnnotationHandle.Rotate ? EditorInteraction.Rotating : EditorInteraction.Resizing;
                return;
            }
        }

        var hit = AnnotationHitTestService.TopmostAt(annotations, p, tolerance / 2);
        // A selected annotation can be grabbed anywhere inside its box, also where an outline has no pixels.
        if (hit is null)
        {
            foreach (var selected in Selection.Items())
                if (AnnotationHitTestService.HandleAt(selected, p, tolerance, RotateHandleOffset) == AnnotationHandle.Body) hit = selected;
        }

        if (hit is not null)
        {
            if (clickCount >= 2 && hit is TextAnnotation text)
            {
                BeginText(text.Position, text);
                return;
            }

            if (shift)
            {
                Selection.Toggle(hit.Id);
                if (!Selection.Contains(hit.Id)) return;
            }
            else if (!Selection.Contains(hit.Id)) Selection.Select(hit.Id);

            _dragOriginals = [.. Selection.Items()];
            _dragStart = p;
            _dragMoved = false;
            History.BeginInteractive();
            Interaction = EditorInteraction.Moving;
            return;
        }

        // Nothing was hit: the edges of the capture region stay adjustable without entering region mode.
        if (BeginRegionDrag(p, allowCreate: false)) return;

        if (clickCount >= 2 && Document.Region.Contains(ToPixel(p)))
        {
            Export(EditorExportAction.Confirm);
            return;
        }

        if (!shift) Selection.Clear();
        _marqueeAdditive = shift;
        _dragStart = p;
        Marquee = new RectD(p.X, p.Y, 0, 0);
        Interaction = EditorInteraction.Marquee;
    }

    private bool BeginRegionDrag(PointD p, bool allowCreate)
    {
        var region = Document.RegionEditor;
        var pixel = ToPixel(p);
        var handle = region.HitTest(pixel, (int)Math.Round(HandleTolerance));
        // Outside region mode only the edges are grabbed; the inside belongs to the annotations.
        if (!allowCreate && handle is SelectionHandle.None or SelectionHandle.Move) return false;

        History.BeginInteractive();
        if (handle == SelectionHandle.None) region.BeginCreate(pixel);
        else region.BeginDrag(handle, pixel);
        Interaction = EditorInteraction.Region;
        return true;
    }

    /// <summary>The move tool drags the capture region as a whole from wherever the pointer is; its size never changes.</summary>
    private void BeginRegionMove(PointD p)
    {
        var region = Document.RegionEditor;
        if (!region.HasSelection) return;
        History.BeginInteractive();
        region.BeginDrag(SelectionHandle.Move, ToPixel(p));
        Interaction = EditorInteraction.Region;
    }

    private void PressText(PointD p)
    {
        var wasEditing = IsTextEditing;
        CommitText();
        var hit = AnnotationHitTestService.TopmostAt(Document.Annotations.Snapshot(), p, 2) as TextAnnotation;
        // A click beside the text that was being typed only finishes it; the next click starts a new one.
        if (hit is null && wasEditing) return;
        BeginText(p, hit);
    }

    private void AddStep(PointD p)
    {
        var properties = ToolProperties.Get(EditorTool.StepCounter);
        History.Run("Add step", () =>
        {
            Document.Annotations.Add(new StepAnnotation
            {
                Center = p, Number = Document.NextStep, Size = properties.StepSize, Shape = properties.StepShape,
                FillColor = properties.Color, StrokeColor = properties.SecondaryColor ?? Rgba.White, Opacity = properties.Opacity,
            });
            Document.NextStep++;
        });
        RememberColor(properties.Color);
        RefreshProperties();
    }

    private void PickColorAt(PointD p)
    {
        var color = ColorAt(ToPixel(p));
        var pickerWasOpen = Properties.IsPickerOpen;
        SetToolQuietly(_previousTool);
        RefreshProperties();
        if (Properties.HasColor)
        {
            Properties.IsPickerOpen = pickerWasOpen;
            Properties.PickColorCommand.Execute(color.ToHex());
        }
        else RememberColor(color);
        UpdateCursor(p);
    }

    private void SetNextStep(int value, string name, string? mergeKey = null)
    {
        value = Math.Clamp(value, 0, 9999);
        History.Run(name, () => Document.NextStep = value, mergeKey);
        RefreshProperties();
    }

    private void OnNextStepEdited(int value)
    {
        value = Math.Clamp(value, 0, 9999);
        if (Selection.Single is StepAnnotation step)
        {
            History.Run("Change step number", () => Document.Annotations.Replace(step with { Number = value }), "step.number");
            Invalidate();
            return;
        }

        // Before the first marker exists the next number is the starting number, which is remembered.
        if (!Document.Annotations.Any(a => a is StepAnnotation) && _settings.StepStartNumber != value)
        {
            _settings.StepStartNumber = value;
            SettingsDirty = true;
        }

        History.Run("Change next number", () => Document.NextStep = value, "step.next");
    }

    private void AddCopies(IReadOnlyList<Annotation> sources, double offset, string name)
    {
        if (sources.Count == 0) return;
        var copies = sources.Select(a => a.Duplicate().Move(offset, offset)).ToArray();
        History.Run(name, () => Document.Annotations.AddRange(copies));
        Selection.SelectMany(copies.Select(c => c.Id));
        Invalidate();
    }

    private bool AdjustSize(int direction)
    {
        var p = Properties;
        if (p.HasThickness) p.Thickness = Math.Clamp(p.Thickness + direction, ToolLimits.MinThickness, ToolLimits.MaxThickness);
        else if (p.HasFont) p.FontSize = Math.Clamp(p.FontSize + direction * 2, ToolLimits.MinFontSize, ToolLimits.MaxFontSize);
        else if (p.HasStepSize) p.StepSize = Math.Clamp(p.StepSize + direction * 2, ToolLimits.MinStepSize, ToolLimits.MaxStepSize);
        else if (p.HasBlur) p.BlurIntensity = Math.Clamp(p.BlurIntensity + direction, ToolLimits.MinEffect, ToolLimits.MaxEffect);
        else if (p.HasPixelSize) p.PixelSize = Math.Clamp(p.PixelSize + direction, ToolLimits.MinEffect, ToolLimits.MaxEffect);
        else return false;
        return true;
    }

    private void AdjustOpacity(double delta)
    {
        if (Properties.HasOpacity) Properties.Opacity = Math.Clamp(Math.Round(Properties.Opacity + delta, 2), 0.05, 1);
    }

    /// <summary>Applies a property change from the panel to whatever the panel is showing.</summary>
    private void ChangeProperties(Func<ToolProperties, ToolProperties> change, string name)
    {
        if (IsTextEditing && TextDraft is { } draft)
        {
            var edited = change(ToolPropertyMapper.FromAnnotation(draft, ToolProperties.Get(EditorTool.Text))).Normalized();
            TextDraft = (TextAnnotation)Normalize(ToolPropertyMapper.Apply(draft, edited));
            StoreToolProperties(EditorTool.Text, change(ToolProperties.Get(EditorTool.Text)));
        }
        else if (!Selection.IsEmpty)
        {
            History.Run("Change " + name, () =>
            {
                foreach (var annotation in Selection.Items())
                {
                    var current = ToolPropertyMapper.FromAnnotation(annotation, ToolProperties.Get(EditorToolInfo.ToolFor(annotation)));
                    Document.Annotations.Replace(Normalize(ToolPropertyMapper.Apply(annotation, change(current).Normalized())));
                }
            }, "property." + name);
        }
        else if (EditorToolInfo.Properties(ActiveTool) != ToolPropertyFlags.None)
        {
            StoreToolProperties(ActiveTool, change(ToolProperties.Get(ActiveTool)));
        }

        Invalidate();
    }

    private void StoreToolProperties(EditorTool tool, ToolProperties properties)
    {
        if (ToolProperties.Set(tool, properties)) SettingsDirty = true;
    }

    private void RememberColor(Rgba color)
    {
        var before = _settings.RecentColors.Count > 0 ? _settings.RecentColors[0] : null;
        Properties.Remember(color);
        if (_settings.RecentColors.Count > 0 && _settings.RecentColors[0] != before) SettingsDirty = true;
    }

    /// <summary>Loads the panel with the properties of the text being typed, the selection, or the active tool.</summary>
    private void RefreshProperties()
    {
        if (IsTextEditing && TextDraft is { } draft)
        {
            Properties.Load(ToolPropertyMapper.FromAnnotation(draft, ToolProperties.Get(EditorTool.Text)),
                EditorToolInfo.Properties(EditorTool.Text), EditorToolInfo.SecondaryColorLabel(EditorTool.Text), Document.NextStep);
        }
        else if (Selection.Items() is { Count: > 0 } selected)
        {
            var first = selected[0];
            var tool = EditorToolInfo.ToolFor(first);
            var flags = ToolPropertyFlags.None;
            foreach (var annotation in selected) flags |= EditorToolInfo.Properties(EditorToolInfo.ToolFor(annotation));
            // The number field edits one marker; with several selected it would be ambiguous.
            if (selected.Count > 1) flags &= ~ToolPropertyFlags.StepStart;
            Properties.Load(ToolPropertyMapper.FromAnnotation(first, ToolProperties.Get(tool)), flags, EditorToolInfo.SecondaryColorLabel(tool),
                first is StepAnnotation step && selected.Count == 1 ? step.Number : Document.NextStep);
        }
        else
        {
            Properties.Load(ToolProperties.Get(ActiveTool), EditorToolInfo.Properties(ActiveTool),
                EditorToolInfo.SecondaryColorLabel(ActiveTool), Document.NextStep);
        }

        OnPropertyChanged(nameof(ShowPanel));
    }

    private void AfterHistoryMove()
    {
        Selection.Prune();
        RefreshProperties();
        Invalidate();
    }

    private void CancelInteraction()
    {
        switch (Interaction)
        {
            case EditorInteraction.None:
                return;
            case EditorInteraction.Drawing:
                Drawing.Cancel();
                break;
            case EditorInteraction.Marquee:
                Marquee = null;
                break;
            case EditorInteraction.Region:
                Document.RegionEditor.End();
                History.CancelInteractive();
                break;
            default:
                History.CancelInteractive();
                break;
        }

        Interaction = EditorInteraction.None;
        _dragOriginals = [];
    }

    private void EndText()
    {
        IsTextEditing = false;
        TextDraft = null;
        _textOriginal = null;
        _loadingText = true;
        TextEditText = "";
        _loadingText = false;
    }

    private Annotation Normalize(Annotation annotation)
    {
        if (annotation is not TextAnnotation text) return annotation;
        var (width, height) = _measurer.Measure(text);
        return text with { Width = width, Height = height };
    }

    private void UpdateCursor(PointD p)
    {
        if (IsRegionMode)
        {
            Cursor = RegionCursor(Document.RegionEditor.HitTest(ToPixel(p), (int)Math.Round(HandleTolerance)), EditorCursor.Cross);
            return;
        }

        switch (ActiveTool)
        {
            case EditorTool.Select:
                if (Selection.Single is { } single)
                {
                    var handle = AnnotationHitTestService.HandleAt(single, p, HandleTolerance, RotateHandleOffset);
                    if (handle != AnnotationHandle.None)
                    {
                        Cursor = HandleCursor(handle, single.Rotation);
                        return;
                    }
                }

                if (AnnotationHitTestService.TopmostAt(Document.Annotations.Snapshot(), p, HandleTolerance / 2) is not null)
                {
                    Cursor = EditorCursor.Move;
                    return;
                }

                var regionHandle = Document.RegionEditor.HitTest(ToPixel(p), (int)Math.Round(HandleTolerance));
                Cursor = regionHandle == SelectionHandle.Move ? EditorCursor.Arrow : RegionCursor(regionHandle, EditorCursor.Arrow);
                break;
            case EditorTool.MoveRegion:
                Cursor = EditorCursor.Move;
                break;
            case EditorTool.Text:
                Cursor = EditorCursor.Text;
                break;
            default:
                Cursor = EditorCursor.Cross;
                break;
        }
    }

    private static EditorCursor RegionCursor(SelectionHandle handle, EditorCursor none) => handle switch
    {
        SelectionHandle.Move => EditorCursor.Move,
        SelectionHandle.East or SelectionHandle.West => EditorCursor.SizeHorizontal,
        SelectionHandle.North or SelectionHandle.South => EditorCursor.SizeVertical,
        SelectionHandle.NorthWest or SelectionHandle.SouthEast => EditorCursor.SizeDiagonalDown,
        SelectionHandle.NorthEast or SelectionHandle.SouthWest => EditorCursor.SizeDiagonalUp,
        _ => none,
    };

    private static EditorCursor HandleCursor(AnnotationHandle handle, double rotation)
    {
        // A rotated box has its handles in other compass directions, so the cursor follows the rotation.
        var quarter = (int)Math.Round(rotation / 45.0);
        EditorCursor[] ring = [EditorCursor.SizeVertical, EditorCursor.SizeDiagonalUp, EditorCursor.SizeHorizontal, EditorCursor.SizeDiagonalDown];
        var index = handle switch
        {
            AnnotationHandle.North or AnnotationHandle.South => 0,
            AnnotationHandle.NorthEast or AnnotationHandle.SouthWest => 1,
            AnnotationHandle.East or AnnotationHandle.West => 2,
            AnnotationHandle.NorthWest or AnnotationHandle.SouthEast => 3,
            AnnotationHandle.Body => -1,
            _ => -2,
        };
        return index switch
        {
            -1 => EditorCursor.Move,
            -2 => EditorCursor.Hand,
            _ => ring[((index + quarter) % 4 + 4) % 4],
        };
    }

    private static ScreenPoint ToPixel(PointD p) => new((int)Math.Floor(p.X), (int)Math.Floor(p.Y));

    private void Invalidate() => VisualChanged?.Invoke();
}
