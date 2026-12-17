using Snipnova.Application.Capture;
using Snipnova.Application.Editing;
using Snipnova.Application.Hotkeys;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;
using Snipnova.Core.Input;
using Snipnova.Core.Platform;
using Snipnova.Core.Selection;
using Snipnova.Core.Settings;
using Snipnova.Infrastructure.Editing;
using Snipnova.Infrastructure.Imaging;
using Snipnova.Infrastructure.Settings;

namespace Snipnova.Application.Tests;

/// <summary>An editor on a 400 x 300 gradient with the capture region (50,50)-(350,250).</summary>
public sealed class EditorFixture : IDisposable
{
    public EditorFixture(AppSettings? settings = null)
    {
        Settings = settings ?? new AppSettings();
        Frame = new CapturedFrame(TestImages.Gradient(400, 300), new ScreenRect(0, 0, 400, 300));
        Region = new SelectionEditor(Frame.FrameBounds);
        Region.Set(new ScreenRect(50, 50, 300, 200));
        Editor = new ScreenshotEditorViewModel(
            Frame, Region, Settings, new ShortcutManager(Settings.Shortcuts.Custom), new SkiaTextMeasurer(), () => [TextAnnotation.DefaultFontFamily]);
        Editor.ExportRequested += Exports.Add;
        Editor.CancelRequested += () => Cancelled++;
    }

    public AppSettings Settings { get; }
    public CapturedFrame Frame { get; }
    public SelectionEditor Region { get; }
    public ScreenshotEditorViewModel Editor { get; }
    public List<EditorExportAction> Exports { get; } = [];
    public int Cancelled { get; private set; }
    public AnnotationCollection Annotations => Editor.Document.Annotations;

    public void Drag(PointD from, PointD to, PointerModifiers modifiers = PointerModifiers.None)
    {
        Editor.OnPointerPressed(from, modifiers);
        Editor.OnPointerMoved(new PointD((from.X + to.X) / 2, (from.Y + to.Y) / 2), modifiers);
        Editor.OnPointerMoved(to, modifiers);
        Editor.OnPointerReleased(to, modifiers);
    }

    public void Click(PointD at, PointerModifiers modifiers = PointerModifiers.None, int clicks = 1)
    {
        Editor.OnPointerPressed(at, modifiers, clicks);
        Editor.OnPointerReleased(at, modifiers);
    }

    public bool Key(string keys) => Editor.HandleKey(HotkeyGesture.Parse(keys));

    public T Draw<T>(EditorTool tool, PointD from, PointD to) where T : Annotation
    {
        Editor.SetTool(tool);
        Drag(from, to);
        return Assert.IsType<T>(Annotations[^1]);
    }

    public void Dispose() => Frame.Dispose();
}

public class ScreenshotEditorTests : IDisposable
{
    private readonly EditorFixture _f = new();
    private ScreenshotEditorViewModel Editor => _f.Editor;

    public void Dispose() => _f.Dispose();

    [Fact]
    public void Drawing_with_a_tool_creates_an_editable_annotation_and_keeps_the_tool()
    {
        Editor.SetTool(EditorTool.Arrow);
        _f.Drag(new(100, 100), new(200, 150));
        var arrow = Assert.IsType<LineAnnotation>(Assert.Single(_f.Annotations));
        Assert.True(arrow.IsArrow);
        Assert.Equal(new PointD(100, 100), arrow.Start);
        Assert.Equal(new PointD(200, 150), arrow.End);
        Assert.Equal(EditorTool.Arrow, Editor.ActiveTool);
        Assert.True(Editor.CanUndo);
        Assert.Equal(EditorInteraction.None, Editor.Interaction);
    }

    [Fact]
    public void A_preview_is_shown_while_dragging_and_the_screenshot_is_never_touched()
    {
        var before = _f.Frame.Pixels.GetPixel(120, 120);
        Editor.SetTool(EditorTool.FilledRectangle);
        Editor.OnPointerPressed(new(100, 100), PointerModifiers.None);
        Editor.OnPointerMoved(new(200, 200), PointerModifiers.None);
        Assert.NotNull(Editor.Drawing.Preview);
        Assert.Empty(_f.Annotations);
        Editor.OnPointerReleased(new(200, 200), PointerModifiers.None);
        Assert.Single(_f.Annotations);
        Assert.Equal(before, _f.Frame.Pixels.GetPixel(120, 120));
    }

    [Fact]
    public void Escape_cancels_a_drawing_in_progress_without_closing_the_editor()
    {
        Editor.SetTool(EditorTool.Rectangle);
        Editor.OnPointerPressed(new(100, 100), PointerModifiers.None);
        Editor.OnPointerMoved(new(200, 200), PointerModifiers.None);
        Assert.True(_f.Key("Escape"));
        Assert.Equal(EditorInteraction.None, Editor.Interaction);
        Assert.Empty(_f.Annotations);
        Assert.Equal(0, _f.Cancelled);
    }

    [Fact]
    public void Escape_works_from_the_most_local_state_outwards()
    {
        var box = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(200, 200));
        Editor.SetTool(EditorTool.Text);
        _f.Click(new(220, 220));
        Assert.True(Editor.IsTextEditing);
        _f.Key("Escape");
        Assert.False(Editor.IsTextEditing);

        Editor.SetTool(EditorTool.Select);
        _f.Click(new(150, 150));
        Assert.Same(box, Editor.Selection.Single);
        Editor.Properties.TogglePickerCommand.Execute("primary");
        Assert.True(Editor.Properties.IsPickerOpen);

        _f.Key("Escape");
        Assert.False(Editor.Properties.IsPickerOpen);
        Assert.False(Editor.Selection.IsEmpty);
        _f.Key("Escape");
        Assert.True(Editor.Selection.IsEmpty);
        Assert.Equal(0, _f.Cancelled);
        _f.Key("Escape");
        Assert.Equal(1, _f.Cancelled);
    }

    [Fact]
    public void Clicking_selects_shift_click_toggles_and_a_rectangle_selects_several()
    {
        var a = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(140, 140));
        var b = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(200, 100), new(240, 140));
        Editor.SetTool(EditorTool.Select);

        _f.Click(new(120, 120));
        Assert.Same(a, Editor.Selection.Single);
        _f.Click(new(220, 120), PointerModifiers.Shift);
        Assert.Equal(2, Editor.Selection.Count);
        _f.Click(new(120, 120), PointerModifiers.Shift);
        Assert.Same(b, Editor.Selection.Single);

        _f.Click(new(300, 220));
        Assert.True(Editor.Selection.IsEmpty);
        _f.Drag(new(90, 90), new(250, 150));
        Assert.Equal(2, Editor.Selection.Count);
        Assert.Null(Editor.Marquee);

        Assert.True(_f.Key("Escape"));
        Assert.True(_f.Key("Ctrl+A"));
        Assert.Equal(2, Editor.Selection.Count);
    }

    [Fact]
    public void Dragging_a_selected_annotation_moves_it_as_one_undo_step()
    {
        var box = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(140, 140));
        Editor.SetTool(EditorTool.Select);
        Editor.OnPointerPressed(new(120, 120), PointerModifiers.None);
        for (var i = 1; i <= 50; i++) Editor.OnPointerMoved(new(120 + i, 120 + i), PointerModifiers.None);
        Editor.OnPointerReleased(new(170, 170), PointerModifiers.None);

        Assert.Equal(box.Bounds.Offset(50, 50), _f.Annotations[0].Bounds);
        Assert.Equal(2, Editor.History.UndoCount);
        Editor.Undo();
        Assert.Equal(box.Bounds, _f.Annotations[0].Bounds);
        Editor.Redo();
        Assert.Equal(box.Bounds.Offset(50, 50), _f.Annotations[0].Bounds);
    }

    [Fact]
    public void A_click_on_an_annotation_is_not_recorded_as_a_move()
    {
        _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(140, 140));
        Editor.SetTool(EditorTool.Select);
        _f.Click(new(120, 120));
        Assert.Equal(1, Editor.History.UndoCount);
    }

    [Fact]
    public void Handles_resize_and_rotate_the_selected_annotation()
    {
        var box = _f.Draw<ShapeAnnotation>(EditorTool.Rectangle, new(100, 100), new(200, 160));
        Editor.SetTool(EditorTool.Select);
        _f.Click(new(100, 130));
        Assert.Same(box, Editor.Selection.Single);

        _f.Drag(new(200, 160), new(260, 200));
        Assert.Equal(new RectD(100, 100, 160, 100), _f.Annotations[0].Bounds);

        var knob = AnnotationHitTestService.HandlePosition(_f.Annotations[0], AnnotationHandle.Rotate, Editor.RotateHandleOffset);
        var centre = _f.Annotations[0].Bounds.Center;
        _f.Drag(knob, new PointD(centre.X + 100, centre.Y));
        Assert.Equal(90, _f.Annotations[0].Rotation, 3);
        Assert.Equal(3, Editor.History.UndoCount);

        Editor.Undo();
        Editor.Undo();
        Assert.Equal(box, _f.Annotations[0]);
    }

    [Fact]
    public void Delete_duplicate_copy_paste_and_stacking_work_from_the_keyboard()
    {
        var a = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(140, 140));
        _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(120, 120), new(160, 160));
        Editor.SetTool(EditorTool.Select);
        _f.Click(new(105, 105));
        Assert.Same(a, Editor.Selection.Single);

        Assert.True(_f.Key("Ctrl+BracketRight"));
        Assert.Equal(1, _f.Annotations.IndexOf(a.Id));
        Assert.True(_f.Key("Ctrl+Shift+BracketLeft"));
        Assert.Equal(0, _f.Annotations.IndexOf(a.Id));

        Assert.True(_f.Key("Ctrl+D"));
        Assert.Equal(3, _f.Annotations.Count);
        var copy = Editor.Selection.Single!;
        Assert.NotEqual(a.Id, copy.Id);
        Assert.Equal(a.Bounds.Offset(12, 12), copy.Bounds);

        Assert.True(_f.Key("Ctrl+Shift+C"));
        Assert.True(_f.Key("Ctrl+V"));
        Assert.Equal(4, _f.Annotations.Count);

        Assert.True(_f.Key("Delete"));
        Assert.Equal(3, _f.Annotations.Count);
        Assert.True(Editor.Selection.IsEmpty);
        Editor.Undo();
        Assert.Equal(4, _f.Annotations.Count);
    }

    [Fact]
    public void Arrow_keys_move_the_selection_by_one_or_ten_pixels()
    {
        var box = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(140, 140));
        Editor.SetTool(EditorTool.Select);
        Assert.False(_f.Key("Right"));
        _f.Click(new(120, 120));

        Assert.True(_f.Key("Right"));
        Assert.True(_f.Key("Right"));
        Assert.True(_f.Key("Shift+Down"));
        Assert.Equal(box.Bounds.Offset(2, 10), _f.Annotations[0].Bounds);
        // Repeated key presses are one step in the history, like a drag.
        Assert.Equal(2, Editor.History.UndoCount);
    }

    [Fact]
    public void Clear_all_removes_everything_and_can_be_undone()
    {
        _f.Draw<ShapeAnnotation>(EditorTool.Rectangle, new(100, 100), new(140, 140));
        _f.Draw<LineAnnotation>(EditorTool.Line, new(100, 100), new(140, 140));
        Assert.True(_f.Key("Ctrl+Shift+Delete"));
        Assert.Empty(_f.Annotations);
        Assert.True(_f.Key("Ctrl+Z"));
        Assert.Equal(2, _f.Annotations.Count);
        Assert.True(_f.Key("Ctrl+Y"));
        Assert.Empty(_f.Annotations);
        Assert.True(_f.Key("Ctrl+Z"));
        Assert.True(_f.Key("Ctrl+Z"));
        Assert.Single(_f.Annotations);
        Assert.True(_f.Key("Ctrl+Shift+Z"));
        Assert.Equal(2, _f.Annotations.Count);
    }

    [Fact]
    public void Tool_shortcuts_switch_tools()
    {
        foreach (var (keys, tool) in new[]
                 {
                     ("P", EditorTool.Pencil), ("L", EditorTool.Line), ("A", EditorTool.Arrow), ("R", EditorTool.Rectangle),
                     ("Shift+R", EditorTool.FilledRectangle), ("O", EditorTool.Ellipse), ("Shift+O", EditorTool.FilledEllipse),
                     ("H", EditorTool.Highlighter), ("T", EditorTool.Text), ("N", EditorTool.StepCounter), ("B", EditorTool.Blur),
                     ("Shift+B", EditorTool.Pixelate), ("I", EditorTool.Invert), ("G", EditorTool.Eyedropper), ("V", EditorTool.Select),
                     ("M", EditorTool.MoveRegion),
                 })
        {
            Assert.True(_f.Key(keys));
            Assert.Equal(tool, Editor.ActiveTool);
            Assert.Equal(tool, Assert.Single(Editor.Tools, t => t.IsActive).Tool);
        }
    }

    [Fact]
    public void The_toolbar_shows_tooltips_with_shortcuts_and_separators_between_groups()
    {
        Assert.Equal(EditorToolInfo.All.Length, Editor.Tools.Count);
        Assert.Equal("Arrow (A)", Editor.Tools.Single(t => t.Tool == EditorTool.Arrow).ToolTip);
        Assert.False(Editor.Tools[0].SeparatorBefore);
        Assert.True(Editor.Tools.Single(t => t.Tool == EditorTool.Pencil).SeparatorBefore);
        Assert.False(Editor.Tools.Single(t => t.Tool == EditorTool.Line).SeparatorBefore);
        Assert.Equal("Undo (Ctrl+Z)", Editor.UndoToolTip);
        Assert.Equal("Pin screenshot (F2)", Editor.PinToolTip);
    }

    [Fact]
    public void Text_is_typed_in_place_committed_and_edited_again_by_double_click()
    {
        Editor.SetTool(EditorTool.Text);
        _f.Click(new(100, 100));
        Assert.True(Editor.IsTextEditing);
        Editor.TextEditText = "Hello\nworld";
        Assert.True(Editor.TextDraft!.Height > Editor.TextDraft.FontSize * 2);
        Assert.True(_f.Key("Ctrl+Enter"));
        Assert.False(Editor.IsTextEditing);

        var text = Assert.IsType<TextAnnotation>(Assert.Single(_f.Annotations));
        Assert.Equal("Hello\nworld", text.Text);
        Assert.Equal(new PointD(100, 100), text.Position);
        Assert.True(text.Width > 20 && text.Height > 20);

        Editor.SetTool(EditorTool.Select);
        _f.Click(new(105, 110), clicks: 2);
        Assert.True(Editor.IsTextEditing);
        Assert.Equal("Hello\nworld", Editor.TextEditText);
        Assert.Equal(text.Id, Editor.HiddenAnnotation);
        Editor.TextEditText = "Changed";
        Editor.CommitText();
        Assert.Equal("Changed", ((TextAnnotation)Assert.Single(_f.Annotations)).Text);
        Assert.True(_f.Annotations[0].Bounds.Height < text.Height);

        Editor.Undo();
        Assert.Equal("Hello\nworld", ((TextAnnotation)_f.Annotations[0]).Text);
    }

    [Fact]
    public void Tool_shortcuts_are_disabled_while_text_is_being_typed()
    {
        Editor.SetTool(EditorTool.Text);
        _f.Click(new(100, 100));
        foreach (var keys in new[] { "R", "V", "Delete", "Left", "Ctrl+A", "Ctrl+Z", "Enter", "Shift+R", "Tab" })
            Assert.False(_f.Key(keys));
        Assert.Equal(EditorTool.Text, Editor.ActiveTool);
        Assert.True(Editor.IsTextEditing);
    }

    [Fact]
    public void Text_formatting_shortcuts_apply_to_the_text_being_typed()
    {
        Editor.SetTool(EditorTool.Text);
        _f.Click(new(100, 100));
        var size = Editor.TextDraft!.FontSize;
        Assert.True(_f.Key("Ctrl+B"));
        Assert.True(_f.Key("Ctrl+I"));
        Assert.True(_f.Key("Ctrl+U"));
        Assert.True(_f.Key("Ctrl+Plus"));
        Editor.Properties.SecondaryHex = "#FFFF00";
        Editor.TextEditText = "x";
        Editor.CommitText();

        var text = (TextAnnotation)Assert.Single(_f.Annotations);
        Assert.True(text is { Bold: true, Italic: true, Underline: true });
        Assert.Equal(size + 2, text.FontSize);
        Assert.Equal(new Rgba(255, 255, 0), text.FillColor);
    }

    [Fact]
    public void Cancelled_or_empty_text_leaves_nothing_behind()
    {
        Editor.SetTool(EditorTool.Text);
        _f.Click(new(100, 100));
        Editor.TextEditText = "discard me";
        Assert.True(_f.Key("Escape"));
        Assert.Empty(_f.Annotations);

        _f.Click(new(100, 100));
        Editor.TextEditText = "   ";
        Editor.CommitText();
        Assert.Empty(_f.Annotations);
        Assert.False(Editor.CanUndo);
    }

    [Fact]
    public void Step_markers_count_up_and_the_counter_can_be_changed()
    {
        Editor.SetTool(EditorTool.StepCounter);
        _f.Click(new(100, 100));
        _f.Click(new(150, 100));
        _f.Click(new(200, 100));
        Assert.Equal([1, 2, 3], _f.Annotations.Cast<StepAnnotation>().Select(s => s.Number));
        Assert.Equal(4, Editor.Properties.NextStep);

        Assert.True(_f.Key("Ctrl+Up"));
        Assert.True(_f.Key("Ctrl+Up"));
        _f.Click(new(250, 100));
        Assert.Equal(6, ((StepAnnotation)_f.Annotations[^1]).Number);
        Assert.True(_f.Key("Ctrl+Down"));
        Assert.Equal(6, Editor.Document.NextStep);

        Assert.True(_f.Key("Shift+N"));
        _f.Click(new(300, 100));
        Assert.Equal(1, ((StepAnnotation)_f.Annotations[^1]).Number);

        // Undoing a marker also gives its number back.
        Editor.Undo();
        Assert.Equal(1, Editor.Document.NextStep);
    }

    [Fact]
    public void Step_shortcuts_only_work_while_the_step_tool_is_active()
    {
        Editor.SetTool(EditorTool.Rectangle);
        Assert.False(_f.Key("Ctrl+Up"));
        Assert.Equal(1, Editor.Document.NextStep);
        // Shift+N is not bound outside the step counter context.
        Assert.False(_f.Key("Shift+N"));
    }

    [Fact]
    public void The_starting_number_and_individual_markers_can_be_edited()
    {
        Editor.SetTool(EditorTool.StepCounter);
        Editor.Properties.NextStep = 10;
        Assert.Equal(10, _f.Settings.Editor.StepStartNumber);
        _f.Click(new(100, 100));
        _f.Click(new(160, 100));
        Assert.Equal([10, 11], _f.Annotations.Cast<StepAnnotation>().Select(s => s.Number));

        Editor.SetTool(EditorTool.Select);
        _f.Click(new(100, 100));
        Assert.Equal(10, Editor.Properties.NextStep);
        Editor.Properties.NextStep = 42;
        Editor.Properties.StepShape = StepShape.RoundedSquare;
        Editor.Properties.StepSize = 50;
        var marker = (StepAnnotation)_f.Annotations[0];
        Assert.Equal((42, StepShape.RoundedSquare, 50d), (marker.Number, marker.Shape, marker.Size));
        Assert.Equal(12, Editor.Document.NextStep);
    }

    [Fact]
    public void Deleting_a_marker_renumbers_the_rest_only_when_asked_to()
    {
        using var renumbering = new EditorFixture(new AppSettings { Editor = { RenumberStepsOnDelete = true } });
        foreach (var f in new[] { _f, renumbering })
        {
            f.Editor.SetTool(EditorTool.StepCounter);
            f.Click(new(100, 100));
            f.Click(new(160, 100));
            f.Click(new(220, 100));
            f.Editor.SetTool(EditorTool.Select);
            f.Click(new(100, 100));
            f.Key("Delete");
        }

        Assert.Equal([2, 3], _f.Annotations.Cast<StepAnnotation>().Select(s => s.Number));
        Assert.Equal(4, _f.Editor.Document.NextStep);
        Assert.Equal([1, 2], renumbering.Annotations.Cast<StepAnnotation>().Select(s => s.Number));
        Assert.Equal(3, renumbering.Editor.Document.NextStep);
    }

    [Fact]
    public void Changing_a_property_updates_the_selected_annotation_and_is_undoable()
    {
        var box = _f.Draw<ShapeAnnotation>(EditorTool.Rectangle, new(100, 100), new(200, 160));
        Editor.SetTool(EditorTool.Select);
        _f.Click(new(100, 130));

        Editor.Properties.ColorHex = "#00FF00";
        Editor.Properties.Thickness = 9;
        Editor.Properties.Opacity = 0.5;
        Editor.Properties.CornerRadius = 10;
        Editor.Properties.SecondaryHex = "#0000FF";
        var changed = (ShapeAnnotation)_f.Annotations[0];
        Assert.Equal(new Rgba(0, 255, 0), changed.StrokeColor);
        Assert.Equal(new Rgba(0, 0, 255), changed.FillColor);
        Assert.Equal((9d, 0.5, 10d), (changed.StrokeThickness, changed.Opacity, changed.CornerRadius));
        Assert.Equal(box.Rect, changed.Rect);

        for (var i = 0; i < 5; i++) Editor.Undo();
        Assert.Equal(box, _f.Annotations[0]);
        // The tool keeps its own properties; editing an annotation does not change them.
        Assert.Equal(3, Editor.ToolProperties.Get(EditorTool.Rectangle).Thickness);
    }

    [Fact]
    public void Dragging_a_slider_is_one_history_entry()
    {
        _f.Draw<ShapeAnnotation>(EditorTool.Rectangle, new(100, 100), new(200, 160));
        Editor.SetTool(EditorTool.Select);
        _f.Click(new(100, 130));
        for (var i = 4; i <= 30; i++) Editor.Properties.Thickness = i;
        Assert.Equal(2, Editor.History.UndoCount);
        Editor.Undo();
        Assert.Equal(3, _f.Annotations[0].StrokeThickness);
    }

    [Fact]
    public void The_panel_shows_only_the_properties_of_the_active_tool()
    {
        Editor.SetTool(EditorTool.Select);
        Assert.False(Editor.Properties.HasAny);
        Assert.False(Editor.ShowPanel);

        Editor.SetTool(EditorTool.Arrow);
        var p = Editor.Properties;
        Assert.True(p is { HasColor: true, HasThickness: true, HasOpacity: true, HasArrowhead: true });
        Assert.False(p.HasFont || p.HasBlur || p.HasCornerRadius || p.HasStepSize || p.HasSecondaryColor);

        Editor.SetTool(EditorTool.Text);
        Assert.True(p is { HasFont: true, HasSecondaryColor: true, SecondaryLabel: "Background" });
        Assert.False(p.HasThickness);

        Editor.SetTool(EditorTool.Blur);
        Assert.True(p is { HasBlur: true, HasColor: false, HasPixelSize: false });
        Editor.SetTool(EditorTool.Pixelate);
        Assert.True(p is { HasPixelSize: true, HasBlur: false });
        Editor.SetTool(EditorTool.StepCounter);
        Assert.True(p is { HasStepSize: true, HasStepStart: true });

        Assert.True(_f.Key("Tab"));
        Assert.False(Editor.ShowPanel);
        Assert.False(_f.Settings.Editor.ShowPropertiesPanel);
        Assert.True(_f.Key("Tab"));
        Assert.True(Editor.ShowPanel);
    }

    [Fact]
    public void Each_tool_remembers_its_properties_and_recent_colours_persist()
    {
        Editor.SetTool(EditorTool.Arrow);
        Editor.Properties.Thickness = 8;
        Editor.Properties.PickColorCommand.Execute("#123456");
        Editor.SetTool(EditorTool.Rectangle);
        Assert.Equal(3, Editor.Properties.Thickness);
        Editor.SetTool(EditorTool.Arrow);
        Assert.Equal(8, Editor.Properties.Thickness);
        Assert.Equal("#123456", Editor.Properties.ColorHex);
        Assert.True(Editor.SettingsDirty);

        // A new session with the same settings starts where this one left off.
        using var next = new EditorFixture(SettingsSerializer.Deserialize(SettingsSerializer.Serialize(_f.Settings)));
        next.Editor.SetTool(EditorTool.Arrow);
        Assert.Equal(8, next.Editor.Properties.Thickness);
        Assert.Equal("#123456", next.Editor.Properties.ColorHex);
        Assert.Equal("#123456", next.Editor.Properties.RecentColors[0]);
    }

    [Fact]
    public void Thickness_and_opacity_shortcuts_adjust_the_active_tool()
    {
        Editor.SetTool(EditorTool.Line);
        Assert.True(_f.Key("Plus"));
        Assert.True(_f.Key("Plus"));
        Assert.True(_f.Key("Minus"));
        Assert.Equal(4, Editor.ToolProperties.Get(EditorTool.Line).Thickness);
        Assert.True(_f.Key("Shift+Minus"));
        Assert.Equal(0.9, Editor.ToolProperties.Get(EditorTool.Line).Opacity, 6);
        Assert.True(_f.Key("Shift+Plus"));
        Assert.Equal(1, Editor.ToolProperties.Get(EditorTool.Line).Opacity, 6);

        Assert.True(_f.Key("C"));
        Assert.True(Editor.Properties.IsPickerOpen);
    }

    [Fact]
    public void The_mouse_wheel_adjusts_a_property_only_while_a_drawing_tool_is_active()
    {
        Editor.SetTool(EditorTool.Select);
        Assert.False(Editor.OnWheel(1));
        Editor.SetTool(EditorTool.Pencil);
        Assert.True(Editor.OnWheel(1));
        Assert.True(Editor.OnWheel(1));
        Assert.True(Editor.OnWheel(-1));
        Assert.Equal(4, Editor.ToolProperties.Get(EditorTool.Pencil).Thickness);
        Editor.SetTool(EditorTool.Blur);
        Assert.True(Editor.OnWheel(1));
        Assert.Equal(13, Editor.ToolProperties.Get(EditorTool.Blur).BlurIntensity);
        Editor.ToggleRegionMode();
        Assert.False(Editor.OnWheel(1));
    }

    [Fact]
    public void The_colour_picker_edits_by_hex_and_by_channel()
    {
        Editor.SetTool(EditorTool.Rectangle);
        var p = Editor.Properties;
        p.TogglePickerCommand.Execute("primary");
        p.HexText = "#102030";
        Assert.Equal("#102030", p.ColorHex);
        Assert.Equal((16d, 32d, 48d, 255d), (p.Red, p.Green, p.Blue, p.Alpha));

        p.Green = 255;
        p.Alpha = 128;
        Assert.Equal("#10FF3080", p.ColorHex);
        Assert.Equal(new Rgba(0x10, 0xFF, 0x30, 0x80), Editor.ToolProperties.Get(EditorTool.Rectangle).Color);

        p.TogglePickerCommand.Execute("secondary");
        p.PickColorCommand.Execute("#FFFFFF");
        Assert.Equal("#FFFFFF", p.SecondaryHex);
        Assert.Equal("#10FF3080", p.ColorHex);
        p.ClearSecondaryCommand.Execute(null);
        Assert.Null(Editor.ToolProperties.Get(EditorTool.Rectangle).SecondaryColor);

        p.HexText = "#ABCDEF";
        p.AddCustomColorCommand.Execute(null);
        Assert.Equal(["#ABCDEF"], _f.Settings.Editor.CustomColors);
    }

    [Fact]
    public void The_eyedropper_picks_a_colour_from_the_screenshot_and_returns_to_the_tool()
    {
        Editor.SetTool(EditorTool.Arrow);
        Assert.True(_f.Key("G"));
        Assert.True(Editor.WantsMagnifier);
        _f.Click(new(100, 60));
        // TestImages.Gradient: B = 10 + x, G = 20 + y, R = 30.
        var expected = new Rgba(30, 80, 110);
        Assert.Equal(expected, Editor.ColorAt(new ScreenPoint(100, 60)));
        Assert.Equal(EditorTool.Arrow, Editor.ActiveTool);
        Assert.Equal(expected, Editor.ToolProperties.Get(EditorTool.Arrow).Color);
        Assert.Equal(expected.ToHex(), _f.Settings.Editor.RecentColors[0]);
        Assert.Empty(_f.Annotations);
    }

    [Fact]
    public void The_capture_region_is_adjusted_in_its_own_mode_and_the_change_is_undoable()
    {
        var box = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(140, 140));
        var original = _f.Region.Selection;
        Assert.True(_f.Key("S"));
        Assert.True(Editor.IsRegionMode);
        Assert.DoesNotContain(Editor.Tools, t => t.IsActive);

        Assert.True(_f.Key("Right"));
        Assert.True(_f.Key("Shift+Down"));
        Assert.Equal(original.Offset(1, 10), _f.Region.Selection);
        Assert.True(_f.Key("Ctrl+Left"));
        Assert.True(_f.Key("Ctrl+Shift+Up"));
        Assert.Equal(new ScreenRect(51, 60, 299, 190), _f.Region.Selection);

        // Annotations stay where they are on the screenshot while the region moves around them.
        Assert.Equal(box.Bounds, _f.Annotations[0].Bounds);

        _f.Drag(new(200, 150), new(220, 160));
        Assert.Equal(new ScreenRect(71, 70, 299, 190), _f.Region.Selection);
        Assert.True(_f.Key("Ctrl+Shift+A"));
        Assert.Equal(_f.Frame.FrameBounds, _f.Region.Selection);

        while (Editor.History.UndoCount > 1) Editor.Undo();
        Assert.Equal(original, _f.Region.Selection);
        Assert.True(_f.Key("Escape"));
        Assert.False(Editor.IsRegionMode);
        Assert.Equal(0, _f.Cancelled);
    }

    [Fact]
    public void Region_shortcuts_are_inactive_outside_region_mode_and_edges_stay_grabbable()
    {
        var original = _f.Region.Selection;
        Editor.SetTool(EditorTool.Select);
        Assert.False(_f.Key("Right"));
        Assert.False(_f.Key("Ctrl+Shift+A"));
        Assert.Equal(original, _f.Region.Selection);

        // The right edge of the region can be dragged with the selection tool.
        _f.Drag(new(350, 150), new(380, 150));
        Assert.Equal(new ScreenRect(50, 50, 330, 200), _f.Region.Selection);
        Editor.OnPointerMoved(new(380, 150), PointerModifiers.None);
        Assert.Equal(EditorCursor.SizeHorizontal, Editor.Cursor);
        Editor.OnPointerMoved(new(200, 150), PointerModifiers.None);
        Assert.Equal(EditorCursor.Arrow, Editor.Cursor);
    }

    [Fact]
    public void The_move_tool_drags_the_capture_region_as_a_whole_and_the_change_is_undoable()
    {
        var box = _f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(140, 140));
        var original = _f.Region.Selection;
        Editor.SetTool(EditorTool.MoveRegion);
        Assert.Equal(EditorTool.MoveRegion, Assert.Single(Editor.Tools, t => t.IsActive).Tool);
        Assert.Equal(EditorCursor.Move, Editor.Cursor);

        // A press on the edge, which resizes with the selection tool, still moves the whole region.
        _f.Drag(new(350, 150), new(380, 170));
        Assert.Equal(original.Offset(30, 20), _f.Region.Selection);
        Assert.Equal(EditorTool.MoveRegion, Editor.ActiveTool);
        Assert.Equal(EditorInteraction.None, Editor.Interaction);

        // Annotations stay where they are on the screenshot, and the tool never draws one.
        Assert.Equal(box.Bounds, Assert.Single(_f.Annotations).Bounds);

        // The drag may start outside the region, and the region never leaves the screenshot.
        _f.Drag(new(10, 10), new(390, 290));
        Assert.Equal(new ScreenRect(100, 100, 300, 200), _f.Region.Selection);

        Editor.Undo();
        Editor.Undo();
        Assert.Equal(original, _f.Region.Selection);
        Assert.Single(_f.Annotations);
    }

    [Fact]
    public void The_move_tool_nudges_the_region_with_the_arrow_keys_and_never_resizes_it()
    {
        var original = _f.Region.Selection;
        Assert.True(_f.Key("M"));
        Assert.Equal(EditorTool.MoveRegion, Editor.ActiveTool);
        Assert.False(Editor.IsRegionMode);

        // A plain click moves nothing and leaves no history entry behind.
        _f.Click(new(200, 150));
        Assert.Equal(original, _f.Region.Selection);
        Assert.False(Editor.CanUndo);

        Assert.True(_f.Key("Right"));
        Assert.True(_f.Key("Shift+Up"));
        var moved = original.Offset(1, -10);
        Assert.Equal(moved, _f.Region.Selection);
        Assert.False(_f.Key("Ctrl+Left"));
        Assert.Equal(moved, _f.Region.Selection);

        // Escape abandons a drag in progress without closing the editor.
        Editor.OnPointerPressed(new(200, 150), PointerModifiers.None);
        Editor.OnPointerMoved(new(230, 190), PointerModifiers.None);
        Assert.Equal(EditorInteraction.Region, Editor.Interaction);
        Assert.Equal(moved.Offset(30, 40), _f.Region.Selection);
        Assert.True(_f.Key("Escape"));
        Assert.Equal(moved, _f.Region.Selection);
        Assert.Equal(0, _f.Cancelled);

        Editor.Undo();
        Assert.Equal(original, _f.Region.Selection);
    }

    [Fact]
    public void A_click_in_region_mode_does_not_destroy_the_region()
    {
        var original = _f.Region.Selection;
        Editor.ToggleRegionMode();
        _f.Click(new(10, 10));
        Assert.Equal(original, _f.Region.Selection);
        Assert.False(Editor.CanUndo);
    }

    [Fact]
    public void Export_shortcuts_raise_the_matching_action()
    {
        foreach (var keys in new[] { "Ctrl+C", "Enter", "Ctrl+S", "Ctrl+Shift+S", "Ctrl+Alt+S", "F2", "Ctrl+O" }) Assert.True(_f.Key(keys));
        Assert.Equal(
            [
                EditorExportAction.Copy, EditorExportAction.Confirm, EditorExportAction.QuickSave, EditorExportAction.SaveAs,
                EditorExportAction.CopyAndSave, EditorExportAction.Pin, EditorExportAction.OpenExternal,
            ], _f.Exports);
    }

    [Fact]
    public void Exporting_commits_text_that_is_still_being_typed()
    {
        Editor.SetTool(EditorTool.Text);
        _f.Click(new(100, 100));
        Editor.TextEditText = "note";
        Editor.ExportCommand.Execute(EditorExportAction.Copy);
        Assert.Equal("note", ((TextAnnotation)Assert.Single(_f.Annotations)).Text);
    }

    [Fact]
    public void Hidden_tools_are_left_out_of_the_toolbar_but_keep_their_shortcut()
    {
        using var f = new EditorFixture(new AppSettings { Editor = { VisibleTools = [EditorTool.Arrow, EditorTool.Select, EditorTool.Blur] } });
        Assert.Equal([EditorTool.Arrow, EditorTool.Select, EditorTool.Blur], f.Editor.Tools.Select(t => t.Tool));
        Assert.True(f.Key("P"));
        Assert.Equal(EditorTool.Pencil, f.Editor.ActiveTool);
    }

    [Fact]
    public void The_start_tool_follows_the_settings()
    {
        using var byDefault = new EditorFixture(new AppSettings { Editor = { DefaultTool = EditorTool.Arrow } });
        Assert.Equal(EditorTool.Arrow, byDefault.Editor.ActiveTool);
        using var remembered = new EditorFixture(new AppSettings { Editor = { DefaultTool = EditorTool.Arrow, RememberLastTool = true, LastTool = EditorTool.Blur } });
        Assert.Equal(EditorTool.Blur, remembered.Editor.ActiveTool);
    }

    [Fact]
    public void Customized_shortcuts_are_honoured()
    {
        var settings = new AppSettings { Shortcuts = { Custom = { ["tool.Pencil"] = "Ctrl+P", [ShortcutIds.Undo] = "" } } };
        using var f = new EditorFixture(settings);
        Assert.False(f.Key("P"));
        Assert.True(f.Key("Ctrl+P"));
        Assert.Equal(EditorTool.Pencil, f.Editor.ActiveTool);
        Assert.Equal("Pencil (Ctrl+P)", f.Editor.Tools.Single(t => t.Tool == EditorTool.Pencil).ToolTip);
        Assert.False(f.Key("Ctrl+Z"));
        Assert.Equal("Undo", f.Editor.UndoToolTip);
    }
}

public class AnnotationFlatteningTests
{
    private readonly SkiaAnnotationFlattener _flattener = new();

    private static (byte R, byte G, byte B) Original(int x, int y) => (30, (byte)(20 + y), (byte)(10 + x));

    [Fact]
    public void The_export_has_the_size_of_the_capture_region_in_physical_pixels()
    {
        using var frame = TestImages.Gradient(200, 120);
        Annotation[] annotations = [new LineAnnotation { Start = new PointD(0, 0), End = new PointD(200, 120) }];
        using var image = _flattener.Flatten(frame, new ScreenRect(20, 10, 101, 57), annotations);
        Assert.Equal((101, 57), (image.Width, image.Height));

        // A region that sticks out of the screenshot is clipped to it.
        using var clipped = _flattener.Flatten(frame, new ScreenRect(150, 100, 500, 500), annotations);
        Assert.Equal((50, 20), (clipped.Width, clipped.Height));
    }

    [Fact]
    public void Without_annotations_the_export_is_exactly_the_cropped_screenshot()
    {
        using var frame = TestImages.Gradient(200, 120);
        using var image = _flattener.Flatten(frame, new ScreenRect(20, 10, 100, 50), []);
        for (var y = 0; y < image.Height; y += 7)
            for (var x = 0; x < image.Width; x += 7)
                Assert.Equal(Original(x + 20, y + 10), image.GetPixel(x, y));
    }

    [Fact]
    public void Annotations_are_drawn_in_stacking_order_at_their_position_inside_the_region()
    {
        using var frame = TestImages.Gradient(200, 120);
        Annotation[] annotations =
        [
            new ShapeAnnotation { Rect = new RectD(40, 30, 40, 40), FillColor = new Rgba(255, 0, 0), StrokeThickness = 0 },
            new ShapeAnnotation { Rect = new RectD(60, 50, 40, 40), FillColor = new Rgba(0, 0, 255), StrokeThickness = 0 },
        ];
        using var image = _flattener.Flatten(frame, new ScreenRect(20, 10, 100, 100), annotations);
        Assert.Equal((255, 0, 0), image.GetPixel(25, 25));
        Assert.Equal((0, 0, 255), image.GetPixel(50, 50));
        Assert.Equal((0, 0, 255), image.GetPixel(75, 75));
        Assert.Equal(Original(25, 15), image.GetPixel(5, 5));
    }

    [Fact]
    public void Annotations_are_clipped_to_the_capture_region()
    {
        using var frame = TestImages.Gradient(200, 120);
        Annotation[] annotations = [new ShapeAnnotation { Rect = new RectD(0, 0, 200, 120), FillColor = new Rgba(0, 255, 0), StrokeThickness = 0 }];
        using var image = _flattener.Flatten(frame, new ScreenRect(50, 50, 30, 20), annotations);
        Assert.Equal((30, 20), (image.Width, image.Height));
        Assert.Equal((0, 255, 0), image.GetPixel(0, 0));
        Assert.Equal((0, 255, 0), image.GetPixel(29, 19));
    }

    [Fact]
    public void Flattening_never_modifies_the_screenshot()
    {
        using var frame = TestImages.Gradient(200, 120);
        Annotation[] annotations =
        [
            new ShapeAnnotation { Rect = new RectD(0, 0, 200, 120), FillColor = Rgba.Black, StrokeThickness = 0 },
            new EffectAnnotation { Rect = new RectD(0, 0, 200, 120), Effect = AnnotationKind.Blur },
            new EffectAnnotation { Rect = new RectD(10, 10, 50, 50), Effect = AnnotationKind.Invert },
        ];
        using var image = _flattener.Flatten(frame, new ScreenRect(0, 0, 200, 120), annotations);
        for (var y = 0; y < frame.Height; y += 5)
            for (var x = 0; x < frame.Width; x += 5)
                Assert.Equal(Original(x, y), frame.GetPixel(x, y));
    }

    [Fact]
    public void Solid_redaction_replaces_every_pixel_underneath_also_in_the_saved_file()
    {
        using var frame = TestImages.Gradient(200, 120);
        var redaction = new ShapeAnnotation { Rect = new RectD(40, 30, 80, 40), FillColor = Rgba.Black, StrokeThickness = 0 };
        using var image = _flattener.Flatten(frame, new ScreenRect(0, 0, 200, 120), [redaction]);

        for (var y = 30; y < 70; y++)
            for (var x = 40; x < 120; x++)
                Assert.Equal((0, 0, 0), image.GetPixel(x, y));
        // Right next to it the screenshot is untouched: the redaction has hard, pixel exact edges.
        Assert.Equal(Original(39, 30), image.GetPixel(39, 30));
        Assert.Equal(Original(120, 69), image.GetPixel(120, 69));

        // The written file is a single flat image: decoding it gives back black, and nothing else is stored in it.
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.Path, "redacted.png");
        using (var stream = File.Create(path)) new SkiaImageEncoderService().Encode(image, ImageFormat.Png, 100, stream);
        using var decoded = SkiaImageDecoder.DecodeFile(path);
        for (var y = 30; y < 70; y += 3)
            for (var x = 40; x < 120; x += 3)
                Assert.Equal((0, 0, 0), decoded.GetPixel(x, y));
    }

    [Fact]
    public void The_redaction_tool_draws_opaque_by_default()
    {
        using var f = new EditorFixture();
        var redaction = f.Draw<ShapeAnnotation>(EditorTool.FilledRectangle, new(100, 100), new(180, 140));
        Assert.Equal(Rgba.Black, redaction.FillColor);
        Assert.Equal(1, redaction.Opacity);
        Assert.Equal(0, redaction.StrokeThickness);

        using var image = _flattener.Flatten(f.Frame.Pixels, f.Region.Selection, f.Annotations.Snapshot());
        Assert.Equal((0, 0, 0), image.GetPixel(100 - 50, 100 - 50));
        Assert.Equal((0, 0, 0), image.GetPixel(179 - 50, 139 - 50));
    }

    [Fact]
    public void Blur_changes_pixels_only_inside_its_rectangle()
    {
        using var frame = PixelBuffer.Allocate(100, 60, isOpaque: true);
        // Vertical black and white stripes blur to grey.
        for (var y = 0; y < 60; y++)
            for (var x = 0; x < 100; x++)
                frame.Row(y).Slice(x * 4, 4).Fill(x / 2 % 2 == 0 ? (byte)0 : (byte)255);

        using var image = _flattener.Flatten(frame, new ScreenRect(0, 0, 100, 60), [new EffectAnnotation { Rect = new RectD(20, 10, 40, 30), Intensity = 10 }]);
        var (r, g, b) = image.GetPixel(40, 25);
        Assert.InRange(r, 90, 165);
        Assert.Equal((r, r), (g, b));
        Assert.Equal(frame.GetPixel(5, 5), image.GetPixel(5, 5));
        Assert.Equal(frame.GetPixel(70, 25), image.GetPixel(70, 25));
        Assert.Equal(frame.GetPixel(40, 45), image.GetPixel(40, 45));
    }

    [Fact]
    public void Pixelation_produces_uniform_blocks()
    {
        using var frame = TestImages.Gradient(200, 120);
        using var image = _flattener.Flatten(frame, new ScreenRect(0, 0, 200, 120),
            [new EffectAnnotation { Rect = new RectD(40, 20, 80, 60), Effect = AnnotationKind.Pixelate, Intensity = 10 }]);
        Assert.Equal(image.GetPixel(41, 21), image.GetPixel(49, 29));
        Assert.Equal(image.GetPixel(50, 30), image.GetPixel(59, 39));
        Assert.NotEqual(image.GetPixel(41, 21), image.GetPixel(51, 21));
        Assert.Equal(Original(39, 20), image.GetPixel(39, 20));
        Assert.Equal(Original(120, 50), image.GetPixel(120, 50));
    }

    [Fact]
    public void Inversion_inverts_the_colours()
    {
        using var frame = TestImages.Gradient(200, 120);
        using var image = _flattener.Flatten(frame, new ScreenRect(0, 0, 200, 120),
            [new EffectAnnotation { Rect = new RectD(40, 20, 80, 60), Effect = AnnotationKind.Invert }]);
        var (r, g, b) = Original(60, 40);
        Assert.Equal(((byte)(255 - r), (byte)(255 - g), (byte)(255 - b)), image.GetPixel(60, 40));
        Assert.Equal(Original(10, 10), image.GetPixel(10, 10));
    }

    [Fact]
    public void Every_annotation_type_renders_and_leaves_a_mark()
    {
        using var frame = TestImages.Gradient(300, 200);
        var measurer = new SkiaTextMeasurer();
        var text = new TextAnnotation { Position = new PointD(20, 150), Text = "Snipnova", FontSize = 24, StrokeColor = Rgba.White, Bold = true, Underline = true };
        var (width, height) = measurer.Measure(text);
        Assert.True(width > 60 && height > 20);
        Annotation[] annotations =
        [
            new StrokeAnnotation { Points = [new(10, 10), new(40, 30), new(70, 10)], StrokeColor = Rgba.White, StrokeThickness = 4 },
            new StrokeAnnotation { Points = [new(10, 50), new(70, 50)], IsHighlighter = true, StrokeColor = Rgba.White, StrokeThickness = 12, Opacity = 0.5 },
            new LineAnnotation { Start = new PointD(100, 10), End = new PointD(160, 10), StrokeColor = Rgba.White, StrokeThickness = 4 },
            new LineAnnotation { Start = new PointD(100, 40), End = new PointD(160, 40), IsArrow = true, StrokeColor = Rgba.White, StrokeThickness = 4 },
            new LineAnnotation { Start = new PointD(100, 60), End = new PointD(160, 60), IsArrow = true, Arrowhead = ArrowheadStyle.Open, StrokeColor = Rgba.White },
            new LineAnnotation { Start = new PointD(100, 80), End = new PointD(160, 80), IsArrow = true, Arrowhead = ArrowheadStyle.Double, StrokeColor = Rgba.White },
            new ShapeAnnotation { Rect = new RectD(200, 10, 60, 40), StrokeColor = Rgba.White, StrokeThickness = 4, CornerRadius = 8 },
            new ShapeAnnotation { Rect = new RectD(200, 70, 60, 40), IsEllipse = true, StrokeColor = Rgba.White, StrokeThickness = 4, Rotation = 30 },
            text with { Width = width, Height = height },
            new StepAnnotation { Center = new PointD(240, 160), Number = 12, Size = 40, FillColor = Rgba.White, StrokeColor = Rgba.Black },
        ];

        using var image = _flattener.Flatten(frame, new ScreenRect(0, 0, 300, 200), annotations);
        (int X, int Y)[] probes = [(36, 22), (40, 50), (130, 10), (120, 40), (130, 60), (130, 80), (230, 10), (230, 160)];
        Assert.All(probes, p => Assert.NotEqual(Original(p.X, p.Y), image.GetPixel(p.X, p.Y)));
        Assert.Equal((255, 255, 255), image.GetPixel(130, 10));
        // Half transparent white over the gradient is lighter than the gradient but not white.
        Assert.InRange(image.GetPixel(40, 50).R, 100, 200);
        // Some text pixels are drawn in the text colour.
        var white = 0;
        for (var y = 150; y < 150 + (int)height; y++)
            for (var x = 20; x < 20 + (int)width; x++)
                if (image.GetPixel(x, y) == (255, 255, 255)) white++;
        Assert.True(white > 50);
    }

    [Fact]
    public void Effect_results_are_cached_per_annotation_and_released_with_the_renderer()
    {
        using var frame = TestImages.Gradient(200, 120);
        using var pixmap = new SkiaSharp.SKPixmap(new SkiaSharp.SKImageInfo(200, 120, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque), frame.Pointer, frame.Stride);
        using var source = SkiaSharp.SKImage.FromPixels(pixmap);
        using var surface = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(200, 120));
        var renderer = new SkiaAnnotationRenderer();
        var blur = new EffectAnnotation { Rect = new RectD(10, 10, 50, 50) };

        for (var i = 0; i < 5; i++) renderer.Render(surface.Canvas, source, [blur]);
        Assert.Equal(1, renderer.CachedEffects);
        // A preview changes with every pointer move and is not kept.
        renderer.Render(surface.Canvas, source, [blur], preview: new EffectAnnotation { Rect = new RectD(80, 10, 50, 50) });
        Assert.Equal(1, renderer.CachedEffects);

        renderer.Dispose();
        Assert.Equal(0, renderer.CachedEffects);
        renderer.Render(surface.Canvas, source, [blur]);
        Assert.Equal(0, renderer.CachedEffects);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void The_exported_resolution_does_not_depend_on_display_scaling(double scaling)
    {
        // The overlay works in device independent units; the frame and everything exported stay in physical pixels.
        var monitor = new ScreenRect(0, 0, 3840, 2160);
        var surfaceWidth = DpiMath.ToLogical(monitor.Width, scaling);
        var surfaceHeight = DpiMath.ToLogical(monitor.Height, scaling);
        var region = new ScreenRect(300, 200, 1201, 801);

        var (x, y, w, h) = CoordinateMapper.FrameToSurface(region, surfaceWidth, surfaceHeight, monitor);
        Assert.Equal(region.Width / scaling, w, 6);
        // A pointer anywhere inside the first on-screen pixel of the region maps back to that pixel.
        var topLeft = CoordinateMapper.SurfaceToFrame(x + 0.5 / scaling, y + 0.5 / scaling, surfaceWidth, surfaceHeight, monitor);
        Assert.Equal(new ScreenPoint(region.X, region.Y), topLeft);
        // One surface unit is "scaling" physical pixels, which is the factor annotations are drawn with on screen.
        Assert.Equal(scaling, monitor.Width / surfaceWidth, 6);

        using var frame = PixelBuffer.Allocate(monitor.Width / 8, monitor.Height / 8, isOpaque: true);
        var small = new ScreenRect(region.X / 8, region.Y / 8, region.Width / 8, region.Height / 8);
        using var image = _flattener.Flatten(frame, small, [new ShapeAnnotation { Rect = new RectD(0, 0, 500, 500) }]);
        Assert.Equal((small.Width, small.Height), (image.Width, image.Height));
    }
}

public class EditorSessionTests
{
    private static readonly MonitorInfo[] Monitors =
    [
        new(0, "main", new ScreenRect(0, 0, 1000, 700), 1, true),
        new(1, "right", new ScreenRect(1000, 0, 800, 600), 1.5, false),
    ];

    private static CaptureOverlayViewModel Create(
        AppSettings? settings = null, CaptureMode mode = CaptureMode.Rectangle, IReadOnlyList<WindowInfo>? windows = null, WindowInfo? active = null)
    {
        var bounds = new ScreenRect(0, 0, 1800, 700);
        var frame = new CapturedFrame(TestImages.Gradient(bounds.Width / 10, bounds.Height / 10), bounds);
        // The frame is a tenth of the desktop so the tests stay fast; window and monitor rectangles scale with it.
        return new CaptureOverlayViewModel(frame, Monitors, windows ?? [], active, PlatformCapabilities.ForWindows(), settings ?? new AppSettings(), mode, null);
    }

    private static void Drag(CaptureOverlayViewModel session, ScreenPoint from, ScreenPoint to)
    {
        session.OnPointerPressed(from);
        session.OnPointerMoved(to);
        session.OnPointerReleased(to);
    }

    [Fact]
    public void Selecting_an_area_opens_the_editor_without_finishing_the_capture()
    {
        var session = Create();
        Assert.Null(session.Annotator);
        Drag(session, new(10, 10), new(59, 39));
        Assert.True(session.IsEditing);
        Assert.NotNull(session.Annotator);
        Assert.False(session.IsCompleted);
        Assert.Equal(new ScreenRect(10, 10, 50, 30), session.FocusRect);
        Assert.Contains("to copy and finish", session.Hint);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Enter_finishes_with_the_annotations_and_the_configured_targets()
    {
        var session = Create();
        Drag(session, new(10, 10), new(59, 39));
        Assert.True(session.HandleKey(HotkeyGesture.Parse("A")));
        Drag(session, new(15, 15), new(40, 30));
        Assert.True(session.HandleKey(HotkeyGesture.Parse("Enter")));

        var selection = await session.Completion;
        Assert.Equal(new ScreenRect(10, 10, 50, 30), selection!.FrameRect);
        Assert.True(selection is { CopyToClipboard: true, SaveToFile: false, RememberOutput: true, Pin: false });
        Assert.IsType<LineAnnotation>(Assert.Single(selection.Annotations!));
        session.Frame.Dispose();
    }

    [Fact]
    public async Task An_unedited_capture_carries_no_annotations()
    {
        var session = Create();
        Drag(session, new(10, 10), new(59, 39));
        session.ConfirmCommand.Execute(null);
        Assert.Null((await session.Completion)!.Annotations);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Windows_and_displays_are_edited_too_and_an_untouched_window_is_still_captured_natively()
    {
        var window = new WindowInfo(7, "Editor", "code", new ScreenRect(100, 100, 400, 300), 1);
        var session = Create(mode: CaptureMode.Application, windows: [window]);
        session.OnPointerMoved(new(20, 20));
        session.OnPointerPressed(new(20, 20));
        Assert.True(session.IsEditing);
        Assert.False(session.IsCompleted);
        session.OnPointerReleased(new(20, 20));

        session.ConfirmCommand.Execute(null);
        var selection = await session.Completion;
        Assert.Equal(CaptureMode.Application, selection!.Mode);
        Assert.Same(window, selection.Window);
        session.Frame.Dispose();

        var edited = Create(mode: CaptureMode.Application, windows: [window]);
        edited.OnPointerMoved(new(20, 20));
        edited.OnPointerPressed(new(20, 20));
        edited.OnPointerReleased(new(20, 20));
        edited.Annotator!.SetTool(EditorTool.FilledRectangle);
        Drag(edited, new(15, 15), new(30, 30));
        edited.ConfirmCommand.Execute(null);
        var annotated = await edited.Completion;
        Assert.Null(annotated!.Window);
        Assert.Single(annotated.Annotations!);
        edited.Frame.Dispose();
    }

    [Fact]
    public async Task The_active_window_button_and_a_display_click_open_the_editor()
    {
        var active = new WindowInfo(3, "Active", "app", new ScreenRect(200, 100, 300, 200), 1);
        var session = Create(active: active);
        session.SelectModeCommand.Execute(CaptureMode.ActiveWindow);
        Assert.True(session.IsEditing);
        Assert.Equal(new ScreenRect(20, 10, 30, 20), session.Editor.Selection);
        session.HandleKey(HotkeyGesture.Parse("F2"));
        var pinned = await session.Completion;
        Assert.True(pinned is { Pin: true, CopyToClipboard: false, SaveToFile: false, RememberOutput: false, Mode: CaptureMode.ActiveWindow });
        session.Frame.Dispose();

        var display = Create(mode: CaptureMode.Fullscreen);
        display.OnPointerMoved(new(150, 10));
        display.OnPointerPressed(new(150, 10));
        Assert.True(display.IsEditing);
        Assert.Equal(new ScreenRect(100, 0, 80, 60), display.Editor.Selection);
        Assert.Equal("right", display.EditorMonitor.Monitor.Name);
        display.Frame.Dispose();
    }

    [Fact]
    public async Task With_the_editor_turned_off_a_selection_is_captured_the_classic_way()
    {
        var session = Create(new AppSettings { Editor = { Enabled = false } });
        Drag(session, new(10, 10), new(59, 39));
        Assert.False(session.IsEditing);
        Assert.Null(session.Annotator);
        session.ConfirmCommand.Execute(null);
        Assert.Equal(new CaptureSelection(CaptureMode.Rectangle, new ScreenRect(10, 10, 50, 30), null, true, false), await session.Completion);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Export_actions_map_to_their_targets()
    {
        async Task<CaptureSelection> Run(string keys)
        {
            var session = Create();
            Drag(session, new(10, 10), new(59, 39));
            Assert.True(session.HandleKey(HotkeyGesture.Parse(keys)));
            var selection = await session.Completion;
            session.Frame.Dispose();
            return selection!;
        }

        Assert.True(await Run("Ctrl+C") is { CopyToClipboard: true, SaveToFile: false, RememberOutput: false });
        Assert.True(await Run("Ctrl+S") is { CopyToClipboard: false, SaveToFile: true, SaveAs: false, RememberOutput: false });
        Assert.True(await Run("Ctrl+Shift+S") is { SaveToFile: true, SaveAs: true });
        Assert.True(await Run("Ctrl+Alt+S") is { CopyToClipboard: true, SaveToFile: true });
        Assert.True(await Run("Ctrl+O") is { OpenExternal: true, CopyToClipboard: false, SaveToFile: false });
    }

    [Fact]
    public void Copying_can_keep_the_editor_open()
    {
        var session = Create(new AppSettings { Editor = { CloseAfterCopy = false } });
        var delivered = new List<CaptureSelection>();
        session.InPlaceExport = selection =>
        {
            delivered.Add(selection);
            return Task.CompletedTask;
        };
        Drag(session, new(10, 10), new(59, 39));
        session.HandleKey(HotkeyGesture.Parse("Ctrl+C"));
        Assert.False(session.IsCompleted);
        Assert.True(Assert.Single(delivered) is { CopyToClipboard: true, SaveToFile: false });

        // Saving still closes, and Enter always finishes.
        session.HandleKey(HotkeyGesture.Parse("Ctrl+S"));
        Assert.True(session.IsCompleted);
        session.Frame.Dispose();
    }

    [Fact]
    public async Task Escape_in_the_editor_cancels_the_capture_only_when_nothing_else_is_active()
    {
        var session = Create();
        Drag(session, new(10, 10), new(59, 39));
        session.Annotator!.SetTool(EditorTool.Rectangle);
        session.OnPointerPressed(new(15, 15));
        session.OnPointerMoved(new(30, 30));
        session.HandleKey(HotkeyGesture.Parse("Escape"));
        Assert.False(session.IsCompleted);
        session.HandleKey(HotkeyGesture.Parse("Escape"));
        Assert.True(session.IsCompleted);
        Assert.Null(await session.Completion);
        session.Frame.Dispose();
    }

    [Fact]
    public void The_magnifier_toggle_and_the_colour_under_the_cursor_work_before_and_during_editing()
    {
        var session = Create();
        var copied = new List<string>();
        session.CopyText = copied.Add;
        session.OnPointerMoved(new(40, 30));
        Assert.True(session.MagnifierEnabled);
        Assert.True(session.HandleKey(HotkeyGesture.Parse("Z")));
        Assert.False(session.MagnifierEnabled);
        Assert.False(session.Settings.Capture.EnableMagnifier);
        Assert.True(session.SettingsDirty);

        Assert.True(session.HandleKey(HotkeyGesture.Parse("Shift+G")));
        Assert.Equal(["#1E3232"], copied);

        Drag(session, new(10, 10), new(59, 39));
        session.OnPointerMoved(new(41, 30));
        Assert.True(session.HandleKey(HotkeyGesture.Parse("Shift+G")));
        Assert.Equal("#1E3233", copied[^1]);
        Assert.True(session.HandleKey(HotkeyGesture.Parse("Z")));
        Assert.True(session.MagnifierEnabled);
        session.Frame.Dispose();
    }

    [Fact]
    public void Capture_shortcuts_keep_working_before_an_area_is_selected()
    {
        var session = Create();
        Assert.True(session.HandleKey(HotkeyGesture.Parse("F")));
        Assert.Equal(CaptureMode.Fullscreen, session.Mode);
        Assert.True(session.HandleKey(HotkeyGesture.Parse("R")));
        Assert.True(session.HandleKey(HotkeyGesture.Parse("S")));
        Assert.True(session.SaveToFile);
        Assert.False(session.HandleKey(HotkeyGesture.Parse("Q")));
        // Editing shortcuts such as the pencil do nothing yet.
        Assert.False(session.HandleKey(HotkeyGesture.Parse("P")));
        Assert.True(session.HandleKey(HotkeyGesture.Parse("Escape")));
        Assert.True(session.IsCompleted);
        session.Frame.Dispose();
    }
}

public class EditorCoordinatorTests
{
    private static readonly MonitorInfo Main = new(0, "main", new ScreenRect(0, 0, 400, 300), 1, true);

    private readonly FakeClipboard _clipboard = new();
    private readonly FakeStorage _storage = new();
    private readonly FakeSettings _settings = new();
    private readonly FakeNotifications _notifications = new();
    private readonly FakePins _pins = new();
    private readonly FakeShell _shell = new();
    private readonly FakeWindows _windows = new();

    private CaptureCoordinator Create(Action<CaptureOverlayViewModel> interact) => new(
        new FakeScreenCapture(), _windows, _windows, new FakeMonitors(Main), new FakeOverlay(interact), new FakeCapabilities(PlatformCapabilities.ForWindows()),
        _settings, new CaptureOutputPipeline(_clipboard, _storage, new FakeDialogs(), TimeProvider.System), _notifications, TimeProvider.System,
        new SkiaAnnotationFlattener(), _pins, _storage, _shell, new SkiaTextMeasurer(), new FakeFonts());

    private static void Select(CaptureOverlayViewModel session)
    {
        session.OnPointerPressed(new(50, 50));
        session.OnPointerMoved(new(249, 149));
        session.OnPointerReleased(new(249, 149));
    }

    private static void Annotate(CaptureOverlayViewModel session)
    {
        Select(session);
        session.Annotator!.SetTool(EditorTool.FilledRectangle);
        session.OnPointerPressed(new(60, 60));
        session.OnPointerMoved(new(100, 100));
        session.OnPointerReleased(new(100, 100));
    }

    [Fact]
    public async Task An_annotated_capture_is_flattened_to_the_region_size_and_copied()
    {
        var result = await Create(session =>
        {
            Annotate(session);
            session.HandleKey(HotkeyGesture.Parse("Enter"));
        }).CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);

        Assert.True(result!.Copied);
        Assert.Equal([(200, 100)], _clipboard.Images);
        Assert.Empty(_notifications.Errors);
    }

    [Fact]
    public async Task Pinning_hands_the_image_to_the_pin_service_at_the_place_it_was_captured()
    {
        var result = await Create(session =>
        {
            Annotate(session);
            session.HandleKey(HotkeyGesture.Parse("F2"));
        }).CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);

        Assert.Equal("Screenshot pinned", result!.Message);
        Assert.True(result.Succeeded);
        Assert.Equal((200, 100, new ScreenPoint(50, 50)), Assert.Single(_pins.Pinned));
        Assert.Empty(_clipboard.Images);
        Assert.Empty(_storage.Saved);
    }

    [Fact]
    public async Task Opening_externally_writes_a_temporary_file_and_opens_it()
    {
        var result = await Create(session =>
        {
            Select(session);
            session.HandleKey(HotkeyGesture.Parse("Ctrl+O"));
        }).CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);

        Assert.Equal("Screenshot opened", result!.Message);
        var path = Assert.Single(_storage.Saved);
        Assert.StartsWith(Path.Combine(Path.GetTempPath(), "Snipnova"), path);
        Assert.EndsWith(".png", path);
        Assert.Equal([path], _shell.Opened);
        Assert.Empty(_clipboard.Images);
    }

    [Fact]
    public async Task One_off_exports_do_not_change_the_configured_output_targets()
    {
        await Create(session =>
        {
            Select(session);
            session.HandleKey(HotkeyGesture.Parse("Ctrl+S"));
        }).CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);

        Assert.Single(_storage.Saved);
        Assert.Empty(_clipboard.Images);
        Assert.True(_settings.Current.Output.CopyToClipboard);
        Assert.False(_settings.Current.Output.SaveToFile);
    }

    [Fact]
    public async Task Copying_with_the_editor_kept_open_delivers_while_the_session_is_running()
    {
        _settings.Current.Editor.CloseAfterCopy = false;
        CaptureOverlayViewModel? running = null;
        var capture = Create(session =>
        {
            running = session;
            Annotate(session);
            session.HandleKey(HotkeyGesture.Parse("Ctrl+C"));
        }).CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);

        // The image is rendered in the background while the overlay stays open.
        for (var i = 0; i < 500 && _clipboard.Images.Count == 0; i++) await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.Equal([(200, 100)], _clipboard.Images);
        Assert.False(running!.IsCompleted);
        Assert.False(capture.IsCompleted);

        running.Cancel();
        Assert.Null(await capture);
        Assert.Single(_clipboard.Images);
    }

    [Fact]
    public async Task Tool_properties_changed_while_editing_are_saved_when_the_session_ends()
    {
        await Create(session =>
        {
            Select(session);
            session.Annotator!.SetTool(EditorTool.Arrow);
            session.Annotator.Properties.Thickness = 11;
            session.Cancel();
        }).CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);

        Assert.Equal(1, _settings.SaveCount);
        Assert.Equal(11, _settings.Current.Editor.ToolProperties["Arrow"].Thickness);
        Assert.Equal(EditorTool.Arrow, _settings.Current.Editor.LastTool);
    }

    [Fact]
    public async Task A_session_that_changed_nothing_does_not_write_settings()
    {
        await Create(session =>
        {
            Select(session);
            session.Cancel();
        }).CaptureAsync(CaptureTrigger.Rectangle, TestContext.Current.CancellationToken);
        Assert.Equal(0, _settings.SaveCount);
    }
}

public class EditorSettingsPersistenceTests
{
    [Fact]
    public void Editor_settings_and_custom_shortcuts_survive_a_round_trip()
    {
        var settings = new AppSettings();
        var e = settings.Editor;
        e.Enabled = false;
        e.DefaultTool = EditorTool.Arrow;
        e.RememberLastTool = true;
        e.LastTool = EditorTool.Blur;
        e.ToolbarPlacement = EditorToolbarPlacement.Bottom;
        e.IconSize = ToolbarIconSize.Large;
        e.ToolbarAppearance = ToolbarAppearance.Solid;
        e.DefaultAnnotationColor = "#00FF00";
        e.DefaultStrokeThickness = 7;
        e.CloseAfterCopy = false;
        e.RenumberStepsOnDelete = true;
        e.StepStartNumber = 5;
        e.VisibleTools = [EditorTool.Text, EditorTool.Select];
        e.RecentColors = ["#112233", "#44556680"];
        e.CustomColors = ["#ABCDEF"];
        e.ToolProperties["Text"] = new ToolProperties { FontSize = 40, Bold = true, Alignment = TextAlignmentMode.Center, SecondaryColor = Rgba.White }.ToStored();
        settings.Shortcuts.Custom["tool.Pencil"] = "Ctrl+Shift+P";
        settings.Shortcuts.Custom[ShortcutIds.Pin] = "";

        var json = SettingsSerializer.Serialize(settings);
        Assert.Contains("\"Ctrl+Shift+P\"", json);
        Assert.Contains("\"visibleTools\"", json);
        var loaded = SettingsSerializer.Deserialize(json);
        Assert.Equal(json, SettingsSerializer.Serialize(loaded));

        var text = new ToolPropertiesService(loaded.Editor).Get(EditorTool.Text);
        Assert.Equal((40d, true, TextAlignmentMode.Center, (Rgba?)Rgba.White), (text.FontSize, text.Bold, text.Alignment, text.SecondaryColor));
        var manager = new ShortcutManager(loaded.Shortcuts.Custom);
        Assert.Equal("Ctrl+Shift+P", manager.Gesture("tool.Pencil").ToString());
        Assert.True(manager.Gesture(ShortcutIds.Pin).IsEmpty);
    }

    [Fact]
    public void Settings_written_before_the_editor_existed_get_its_defaults()
    {
        var loaded = SettingsSerializer.Deserialize("""{ "schemaVersion": 2, "output": { "quality": 80 } }""");
        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.True(loaded.Editor.Enabled);
        Assert.Equal(EditorToolInfo.All, loaded.Editor.VisibleTools);
        Assert.Empty(loaded.Shortcuts.Custom);
        Assert.Equal(80, loaded.Output.Quality);
    }
}

public class KeyboardShortcutsViewModelTests
{
    private readonly FakeSettings _settings = new();

    private ShortcutEntryViewModel Entry(KeyboardShortcutsViewModel vm, string id) => vm.Groups.SelectMany(g => g.Items).Single(e => e.Definition.Id == id);

    [Fact]
    public void Shortcuts_are_grouped_by_context()
    {
        var vm = new KeyboardShortcutsViewModel(_settings);
        Assert.Equal(
            ["Screenshot capture", "Screenshot editing", "Annotation selection", "Capture-region adjustment", "Text editing", "Step counter", "Pinned screenshot"],
            vm.Groups.Select(g => g.Title));
        Assert.Equal("Ctrl+Z", Entry(vm, ShortcutIds.Undo).Gesture);
        Assert.True(Entry(vm, "selection.move") is { IsFixed: true, FixedKeys: "Arrow keys", IsEditable: false });
        Assert.Equal(0, _settings.SaveCount);
    }

    [Fact]
    public void Changing_a_shortcut_saves_it()
    {
        var vm = new KeyboardShortcutsViewModel(_settings);
        var pencil = Entry(vm, "tool.Pencil");
        pencil.Gesture = "Ctrl+P";
        Assert.Equal("Ctrl+P", _settings.Current.Shortcuts.Custom["tool.Pencil"]);
        Assert.True(pencil.IsCustomized);
        Assert.False(pencil.HasMessage);
        Assert.Equal(1, _settings.SaveCount);
    }

    [Fact]
    public void A_conflict_is_refused_explained_and_the_row_reverts()
    {
        var vm = new KeyboardShortcutsViewModel(_settings);
        var pencil = Entry(vm, "tool.Pencil");
        pencil.Gesture = "L";
        Assert.Equal("P", pencil.Gesture);
        Assert.Contains("Line", pencil.Message);
        Assert.Empty(_settings.Current.Shortcuts.Custom);
        // The same key in another context is fine.
        var close = Entry(vm, ShortcutIds.PinClose);
        close.Gesture = "L";
        Assert.Equal("L", close.Gesture);
        Assert.False(close.HasMessage);
    }

    [Fact]
    public void Shortcuts_can_be_removed_and_restored_one_by_one_or_all_at_once()
    {
        var vm = new KeyboardShortcutsViewModel(_settings);
        var undo = Entry(vm, ShortcutIds.Undo);
        undo.ClearCommand.Execute(null);
        Assert.Equal("", undo.Gesture);
        Assert.Equal("", _settings.Current.Shortcuts.Custom[ShortcutIds.Undo]);

        undo.ResetCommand.Execute(null);
        Assert.Equal("Ctrl+Z", undo.Gesture);
        Assert.False(undo.IsCustomized);
        Assert.Empty(_settings.Current.Shortcuts.Custom);

        Entry(vm, "tool.Pencil").Gesture = "Ctrl+P";
        Entry(vm, "tool.Line").Gesture = "Ctrl+L";
        vm.ResetAllCommand.Execute(null);
        Assert.Empty(_settings.Current.Shortcuts.Custom);
        Assert.Equal("P", Entry(vm, "tool.Pencil").Gesture);
    }

    [Fact]
    public void Search_filters_by_name_and_by_key()
    {
        var vm = new KeyboardShortcutsViewModel(_settings) { Search = "pixelate" };
        Assert.Equal("tool.Pixelate", Assert.Single(Assert.Single(vm.Groups).Items).Definition.Id);
        vm.Search = "Ctrl+Shift+S";
        Assert.Contains(vm.Groups.SelectMany(g => g.Items), e => e.Definition.Id == ShortcutIds.SaveAs);
        vm.Search = "zzz";
        Assert.False(vm.HasResults);
        vm.Search = "";
        Assert.Equal(7, vm.Groups.Count);
    }
}

public class EditorSettingsViewModelTests
{
    private readonly FakeSettings _settings = new();

    private SettingsViewModel Create()
    {
        var caps = new FakeCapabilities(PlatformCapabilities.ForWindows());
        var hotkeys = new FakeHotkeys();
        var systemOverride = new FakeSystemOverride();
        var manager = new HotkeyManager(hotkeys, _settings, caps, systemOverride);
        manager.Apply();
        return new SettingsViewModel(_settings, caps, new FakeAutoStart(), new FakeDialogs(), new FakeShell(), new FakeStorage(), manager, systemOverride);
    }

    [Fact]
    public void The_editor_page_loads_and_stores_its_settings()
    {
        using var vm = Create();
        Assert.Contains("Editor", vm.Sections);
        Assert.Contains("Keyboard Shortcuts", vm.Sections);
        Assert.True(vm.EditorEnabled);
        Assert.DoesNotContain(EditorTool.Eyedropper, vm.DefaultTools);
        Assert.Equal(0, _settings.SaveCount);

        vm.EditorEnabled = false;
        vm.DefaultTool = EditorTool.Arrow;
        vm.IconSize = ToolbarIconSize.Small;
        vm.EditorToolbarPlacement = EditorToolbarPlacement.Top;
        vm.ToolbarAppearance = ToolbarAppearance.Solid;
        vm.CloseAfterCopy = false;
        vm.RenumberStepsOnDelete = true;
        vm.SetAnnotationColorCommand.Execute("#0090FF");
        vm.DefaultStrokeThickness = 6.4;

        var e = _settings.Current.Editor;
        Assert.False(e.Enabled);
        Assert.Equal(EditorTool.Arrow, e.DefaultTool);
        Assert.Equal(ToolbarIconSize.Small, e.IconSize);
        Assert.Equal(EditorToolbarPlacement.Top, e.ToolbarPlacement);
        Assert.Equal(ToolbarAppearance.Solid, e.ToolbarAppearance);
        Assert.False(e.CloseAfterCopy);
        Assert.True(e.RenumberStepsOnDelete);
        Assert.Equal("#0090FF", e.DefaultAnnotationColor);
        Assert.Equal(6, e.DefaultStrokeThickness);
        Assert.Equal(9, _settings.SaveCount);
    }

    [Fact]
    public void Changing_a_default_reaches_tools_that_had_remembered_properties()
    {
        _settings.Current.Editor.ToolProperties["Line"] = new ToolProperties { Thickness = 2 }.ToStored();
        using var vm = Create();
        vm.DefaultStrokeThickness = 8;
        Assert.Equal(8, new ToolPropertiesService(_settings.Current.Editor).Get(EditorTool.Line).Thickness);
    }

    [Fact]
    public void Toolbar_tools_can_be_hidden_reordered_and_reset()
    {
        using var vm = Create();
        Assert.Equal(EditorToolInfo.All, vm.ToolbarTools.Select(t => t.Tool));

        vm.ToolbarTools.Single(t => t.Tool == EditorTool.Invert).IsVisible = false;
        vm.ToolbarTools.Single(t => t.Tool == EditorTool.Arrow).MoveUpCommand.Execute(null);
        vm.ToolbarTools[0].MoveUpCommand.Execute(null);
        var visible = _settings.Current.Editor.VisibleTools;
        Assert.DoesNotContain(EditorTool.Invert, visible);
        Assert.Equal([EditorTool.Select, EditorTool.MoveRegion, EditorTool.Pencil, EditorTool.Arrow, EditorTool.Line], visible.Take(5));
        Assert.Equal(2, _settings.SaveCount);

        // Reopening the page shows the stored order with the hidden tool still listed.
        using var reopened = Create();
        Assert.Equal(EditorToolInfo.All.Length, reopened.ToolbarTools.Count);
        Assert.False(reopened.ToolbarTools.Single(t => t.Tool == EditorTool.Invert).IsVisible);
        Assert.Equal(EditorTool.Arrow, reopened.ToolbarTools[3].Tool);

        reopened.ResetToolbarToolsCommand.Execute(null);
        Assert.Equal(EditorToolInfo.All, _settings.Current.Editor.VisibleTools);
        Assert.All(reopened.ToolbarTools, t => Assert.True(t.IsVisible));
    }
}

public class UniqueScreenshotNameTests
{
    [Fact]
    public async Task Quick_saves_in_the_same_second_get_distinct_file_names()
    {
        using var directory = new TempDirectory();
        var storage = new Snipnova.Infrastructure.Storage.ScreenshotStorageService(new SkiaImageEncoderService(), () => directory.Path);
        using var image = TestImages.Gradient(8, 8);
        var timestamp = new DateTime(2026, 12, 17, 11, 16, 0);
        var paths = new List<string>();
        for (var i = 0; i < 3; i++) paths.Add(await storage.SaveAsync(image, new OutputSettings(), timestamp, TestContext.Current.CancellationToken));

        Assert.Equal(3, paths.Distinct().Count());
        Assert.All(paths, p => Assert.True(File.Exists(p)));
        Assert.Equal("Screenshot_2026-12-17_11-16-00.png", Path.GetFileName(paths[0]));
        Assert.Equal(Path.Combine(directory.Path, "Screenshot"), Path.GetDirectoryName(paths[0]));
    }
}
