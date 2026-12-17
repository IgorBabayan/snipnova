using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Input;
using Snipnova.Core.Selection;
using Snipnova.Core.Settings;

namespace Snipnova.Core.Tests;

public class RgbaTests
{
    [Theory]
    [InlineData("#E5484D", 0xE5, 0x48, 0x4D, 255)]
    [InlineData("e5484d", 0xE5, 0x48, 0x4D, 255)]
    [InlineData("#fff", 255, 255, 255, 255)]
    [InlineData("#00000080", 0, 0, 0, 0x80)]
    public void Parses_hex_colours(string text, int r, int g, int b, int a)
    {
        Assert.True(Rgba.TryParse(text, out var color));
        Assert.Equal(new Rgba((byte)r, (byte)g, (byte)b, (byte)a), color);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("red")]
    public void Rejects_anything_else(string text) => Assert.False(Rgba.TryParse(text, out _));

    [Fact]
    public void Formats_alpha_only_when_translucent()
    {
        Assert.Equal("#0A141E", new Rgba(10, 20, 30).ToHex());
        Assert.Equal("#0A141E80", new Rgba(10, 20, 30, 128).ToHex());
    }
}

public class AnnotationCollectionTests
{
    private static ShapeAnnotation Box(double x = 0) => new() { Rect = new RectD(x, 0, 10, 10) };

    [Fact]
    public void Annotations_are_created_replaced_and_deleted_by_id()
    {
        var list = new AnnotationCollection();
        var a = Box();
        var b = Box(20);
        list.Add(a);
        list.Add(b);
        Assert.Equal(2, list.Count);
        Assert.Equal(1, list.IndexOf(b.Id));

        Assert.True(list.Replace(a with { StrokeThickness = 9 }));
        Assert.Equal(9, list.Find(a.Id)!.StrokeThickness);
        Assert.False(list.Replace(Box()));

        Assert.Equal(1, list.Remove(new HashSet<Guid> { a.Id }));
        Assert.Same(b, Assert.Single(list));
    }

    [Fact]
    public void A_snapshot_never_changes_after_it_was_taken()
    {
        var list = new AnnotationCollection();
        list.Add(Box());
        var snapshot = list.Snapshot();
        var version = list.Version;
        list.Add(Box());
        list.Clear();
        Assert.Single(snapshot);
        Assert.True(list.Version > version);
    }

    [Fact]
    public void Stacking_order_can_be_changed_step_by_step_and_to_the_ends()
    {
        var list = new AnnotationCollection();
        var items = new[] { Box(), Box(), Box(), Box() };
        list.AddRange(items);
        var second = new HashSet<Guid> { items[1].Id };

        list.BringForward(second);
        Assert.Equal(2, list.IndexOf(items[1].Id));
        list.SendBackward(second);
        Assert.Equal(1, list.IndexOf(items[1].Id));
        list.BringToFront(second);
        Assert.Equal(3, list.IndexOf(items[1].Id));
        list.SendToBack(second);
        Assert.Equal(0, list.IndexOf(items[1].Id));

        // Already at the back: nothing changes, so nothing is recorded as a change either.
        var version = list.Version;
        list.SendToBack(second);
        list.SendBackward(second);
        Assert.Equal(version, list.Version);
    }

    [Fact]
    public void Several_annotations_keep_their_relative_order_when_restacked()
    {
        var list = new AnnotationCollection();
        var items = new[] { Box(), Box(), Box() };
        list.AddRange(items);
        list.BringToFront(new HashSet<Guid> { items[0].Id, items[1].Id });
        Assert.Equal([items[2].Id, items[0].Id, items[1].Id], list.Select(a => a.Id));
    }

    [Fact]
    public void A_duplicate_is_equal_except_for_its_identity()
    {
        var original = Box();
        var copy = original.Duplicate();
        Assert.NotEqual(original.Id, copy.Id);
        Assert.Equal(original, copy with { Id = original.Id });
    }
}

public class AnnotationHitTestTests
{
    [Fact]
    public void An_outline_is_hit_on_its_border_only()
    {
        var box = new ShapeAnnotation { Rect = new RectD(100, 100, 200, 100), StrokeThickness = 4 };
        Assert.True(AnnotationHitTestService.Hit(box, new PointD(100, 150), 3));
        Assert.True(AnnotationHitTestService.Hit(box, new PointD(302, 150), 3));
        Assert.False(AnnotationHitTestService.Hit(box, new PointD(200, 150), 3));
        Assert.False(AnnotationHitTestService.Hit(box, new PointD(320, 150), 3));
    }

    [Fact]
    public void A_filled_shape_is_hit_anywhere_inside()
    {
        var box = new ShapeAnnotation { Rect = new RectD(100, 100, 200, 100), FillColor = Rgba.Black, StrokeThickness = 0 };
        Assert.True(AnnotationHitTestService.Hit(box, new PointD(200, 150), 0));
        var ellipse = box with { IsEllipse = true };
        Assert.True(AnnotationHitTestService.Hit(ellipse, new PointD(200, 150), 0));
        // The corner of the bounding box is outside the ellipse.
        Assert.False(AnnotationHitTestService.Hit(ellipse, new PointD(104, 104), 0));
    }

    [Fact]
    public void An_ellipse_outline_is_hit_on_its_curve_only()
    {
        var ellipse = new ShapeAnnotation { Rect = new RectD(0, 0, 200, 100), IsEllipse = true, StrokeThickness = 2 };
        Assert.True(AnnotationHitTestService.Hit(ellipse, new PointD(0, 50), 3));
        Assert.True(AnnotationHitTestService.Hit(ellipse, new PointD(100, 0), 3));
        Assert.False(AnnotationHitTestService.Hit(ellipse, new PointD(100, 50), 3));
    }

    [Fact]
    public void Lines_and_strokes_are_hit_near_their_path()
    {
        var line = new LineAnnotation { Start = new PointD(0, 0), End = new PointD(100, 100), StrokeThickness = 2 };
        Assert.True(AnnotationHitTestService.Hit(line, new PointD(50, 52), 3));
        Assert.False(AnnotationHitTestService.Hit(line, new PointD(80, 20), 3));

        var stroke = new StrokeAnnotation { Points = [new(0, 0), new(50, 0), new(50, 50)], StrokeThickness = 2 };
        Assert.True(AnnotationHitTestService.Hit(stroke, new PointD(50, 25), 2));
        Assert.False(AnnotationHitTestService.Hit(stroke, new PointD(20, 30), 2));
    }

    [Fact]
    public void Rotation_is_taken_into_account()
    {
        // A wide filled bar turned upright: it now covers points above and below its centre, not left and right.
        var bar = new ShapeAnnotation { Rect = new RectD(0, 40, 100, 20), FillColor = Rgba.Black, StrokeThickness = 0, Rotation = 90 };
        Assert.True(AnnotationHitTestService.Hit(bar, new PointD(50, 5), 0));
        Assert.False(AnnotationHitTestService.Hit(bar, new PointD(5, 50), 0));
    }

    [Fact]
    public void The_topmost_annotation_wins()
    {
        var bottom = new ShapeAnnotation { Rect = new RectD(0, 0, 50, 50), FillColor = Rgba.Black, StrokeThickness = 0 };
        var top = new ShapeAnnotation { Rect = new RectD(25, 25, 50, 50), FillColor = Rgba.White, StrokeThickness = 0 };
        Annotation[] items = [bottom, top];
        Assert.Same(top, AnnotationHitTestService.TopmostAt(items, new PointD(30, 30), 0));
        Assert.Same(bottom, AnnotationHitTestService.TopmostAt(items, new PointD(10, 10), 0));
        Assert.Null(AnnotationHitTestService.TopmostAt(items, new PointD(90, 90), 0));
    }

    [Fact]
    public void A_selection_rectangle_finds_what_it_touches()
    {
        Annotation[] items =
        [
            new ShapeAnnotation { Rect = new RectD(0, 0, 10, 10) },
            new ShapeAnnotation { Rect = new RectD(100, 100, 10, 10) },
            new LineAnnotation { Start = new PointD(40, 40), End = new PointD(60, 60) },
        ];
        var found = AnnotationHitTestService.InRect(items, new RectD(5, 5, 40, 40));
        Assert.Equal([items[0], items[2]], found);
    }

    [Fact]
    public void Handles_are_found_before_the_body()
    {
        var box = new ShapeAnnotation { Rect = new RectD(100, 100, 100, 60) };
        Assert.Equal(AnnotationHandle.NorthWest, AnnotationHitTestService.HandleAt(box, new PointD(101, 99), 6, 24));
        Assert.Equal(AnnotationHandle.East, AnnotationHitTestService.HandleAt(box, new PointD(200, 130), 6, 24));
        Assert.Equal(AnnotationHandle.Rotate, AnnotationHitTestService.HandleAt(box, new PointD(150, 76), 6, 24));
        Assert.Equal(AnnotationHandle.Body, AnnotationHitTestService.HandleAt(box, new PointD(150, 130), 6, 24));
        Assert.Equal(AnnotationHandle.None, AnnotationHitTestService.HandleAt(box, new PointD(300, 300), 6, 24));

        var line = new LineAnnotation { Start = new PointD(0, 0), End = new PointD(100, 0) };
        Assert.Equal(AnnotationHandle.LineStart, AnnotationHitTestService.HandleAt(line, new PointD(2, 1), 6, 24));
        Assert.Equal(AnnotationHandle.LineEnd, AnnotationHitTestService.HandleAt(line, new PointD(99, 1), 6, 24));
    }
}

public class AnnotationTransformTests
{
    [Fact]
    public void Moving_shifts_every_kind_of_annotation()
    {
        Annotation[] items =
        [
            new ShapeAnnotation { Rect = new RectD(10, 10, 20, 20) },
            new LineAnnotation { Start = new PointD(10, 10), End = new PointD(30, 30) },
            new StrokeAnnotation { Points = [new(10, 10), new(30, 30)] },
            new TextAnnotation { Position = new PointD(10, 10), Width = 20, Height = 20 },
            new StepAnnotation { Center = new PointD(20, 20), Size = 20 },
            new EffectAnnotation { Rect = new RectD(10, 10, 20, 20) },
        ];
        foreach (var item in items)
        {
            var moved = item.Move(5, -3);
            Assert.Equal(item.Bounds.Offset(5, -3), moved.Bounds);
            Assert.Equal(item.Id, moved.Id);
        }
    }

    [Fact]
    public void Resizing_by_a_corner_keeps_the_opposite_corner()
    {
        var box = new ShapeAnnotation { Rect = new RectD(100, 100, 100, 50) };
        var resized = AnnotationTransforms.Resize(box, AnnotationHandle.SouthEast, new PointD(260, 180), keepAspect: false, fromCenter: false);
        Assert.Equal(new RectD(100, 100, 160, 80), resized.Bounds);

        var flipped = AnnotationTransforms.Resize(box, AnnotationHandle.East, new PointD(60, 0), keepAspect: false, fromCenter: false);
        Assert.Equal(new RectD(60, 100, 40, 50), flipped.Bounds);
    }

    [Fact]
    public void Resizing_can_keep_proportions_and_grow_from_the_centre()
    {
        var box = new ShapeAnnotation { Rect = new RectD(100, 100, 100, 50) };
        var proportional = AnnotationTransforms.Resize(box, AnnotationHandle.SouthEast, new PointD(300, 160), keepAspect: true, fromCenter: false);
        Assert.Equal(new RectD(100, 100, 200, 100), proportional.Bounds);

        var centred = AnnotationTransforms.Resize(box, AnnotationHandle.East, new PointD(220, 0), keepAspect: false, fromCenter: true);
        Assert.Equal(new RectD(80, 100, 140, 50), centred.Bounds);
    }

    [Fact]
    public void Resizing_a_rotated_annotation_keeps_the_opposite_side_in_place_on_screen()
    {
        var box = new ShapeAnnotation { Rect = new RectD(100, 100, 100, 40), Rotation = 90 };
        var fixedBefore = AnnotationHitTestService.HandlePosition(box, AnnotationHandle.West, 0);
        var target = AnnotationHitTestService.HandlePosition(box, AnnotationHandle.East, 0) + new PointD(0, 60);

        var resized = AnnotationTransforms.Resize(box, AnnotationHandle.East, target, keepAspect: false, fromCenter: false);
        var fixedAfter = AnnotationHitTestService.HandlePosition(resized, AnnotationHandle.West, 0);
        Assert.Equal(fixedBefore.X, fixedAfter.X, 6);
        Assert.Equal(fixedBefore.Y, fixedAfter.Y, 6);
        Assert.Equal(160, resized.Bounds.Width, 6);
        Assert.Equal(40, resized.Bounds.Height, 6);
    }

    [Fact]
    public void Line_end_points_move_independently_and_snap_with_shift()
    {
        var line = new LineAnnotation { Start = new PointD(0, 0), End = new PointD(100, 0) };
        var moved = (LineAnnotation)AnnotationTransforms.Resize(line, AnnotationHandle.LineEnd, new PointD(80, 70), false, false);
        Assert.Equal(new PointD(0, 0), moved.Start);
        Assert.Equal(new PointD(80, 70), moved.End);

        var snapped = (LineAnnotation)AnnotationTransforms.Resize(line, AnnotationHandle.LineEnd, new PointD(100, 90), keepAspect: true, false);
        Assert.Equal(snapped.End.X, snapped.End.Y, 6);
    }

    [Fact]
    public void Text_scales_its_font_and_steps_scale_their_size()
    {
        var text = new TextAnnotation { Position = new PointD(0, 0), FontSize = 20, Width = 100, Height = 30 };
        var bigger = (TextAnnotation)AnnotationTransforms.Resize(text, AnnotationHandle.SouthEast, new PointD(200, 60), false, false);
        Assert.Equal(40, bigger.FontSize, 6);

        var step = new StepAnnotation { Center = new PointD(50, 50), Size = 20 };
        var grown = (StepAnnotation)AnnotationTransforms.Resize(step, AnnotationHandle.SouthEast, new PointD(80, 80), false, false);
        Assert.Equal(40, grown.Size, 6);
    }

    [Fact]
    public void Rotation_follows_the_pointer_and_snaps_to_fifteen_degrees()
    {
        var box = new ShapeAnnotation { Rect = new RectD(0, 0, 100, 100) };
        Assert.Equal(90, AnnotationTransforms.Rotate(box, new PointD(200, 50), snap: false).Rotation, 6);
        Assert.Equal(0, AnnotationTransforms.Rotate(box, new PointD(50, -100), snap: false).Rotation, 6);
        Assert.Equal(45, AnnotationTransforms.Rotate(box, new PointD(152, -45), snap: true).Rotation, 6);

        // Effects and lines are not rotatable; asking changes nothing.
        var blur = new EffectAnnotation { Rect = new RectD(0, 0, 10, 10) };
        Assert.Same(blur, AnnotationTransforms.Rotate(blur, new PointD(50, 0), false));
    }

    [Fact]
    public void Scaling_a_stroke_scales_its_points()
    {
        var stroke = new StrokeAnnotation { Points = [new(0, 0), new(10, 20)] };
        var scaled = (StrokeAnnotation)stroke.WithBounds(new RectD(100, 100, 20, 60));
        Assert.Equal([new PointD(100, 100), new PointD(120, 160)], scaled.Points);
    }
}

public class DrawingToolControllerTests
{
    private readonly DrawingToolController _controller = new();
    private readonly ToolProperties _properties = new() { Color = new Rgba(1, 2, 3), Thickness = 5, Opacity = 0.5, CornerRadius = 4 };

    private Annotation? Drag(EditorTool tool, PointD from, PointD to, bool shift = false, bool alt = false)
    {
        _controller.Begin(tool, from, _properties);
        _controller.Update(to, shift, alt);
        return _controller.Complete();
    }

    [Fact]
    public void Every_drag_tool_creates_its_annotation_with_the_tool_properties()
    {
        var rect = Assert.IsType<ShapeAnnotation>(Drag(EditorTool.Rectangle, new(10, 10), new(60, 40)));
        Assert.Equal(new RectD(10, 10, 50, 30), rect.Rect);
        Assert.Equal(new Rgba(1, 2, 3), rect.StrokeColor);
        Assert.Equal(5, rect.StrokeThickness);
        Assert.Equal(0.5, rect.Opacity);
        Assert.Equal(4, rect.CornerRadius);
        Assert.False(rect.IsFilled);

        var filled = Assert.IsType<ShapeAnnotation>(Drag(EditorTool.FilledEllipse, new(10, 10), new(60, 40)));
        Assert.True(filled.IsEllipse);
        Assert.Equal(new Rgba(1, 2, 3), filled.FillColor);
        Assert.Equal(0, filled.StrokeThickness);

        Assert.True(Assert.IsType<LineAnnotation>(Drag(EditorTool.Arrow, new(0, 0), new(50, 0))).IsArrow);
        Assert.False(Assert.IsType<LineAnnotation>(Drag(EditorTool.Line, new(0, 0), new(50, 0))).IsArrow);
        Assert.True(Assert.IsType<StrokeAnnotation>(Drag(EditorTool.Highlighter, new(0, 0), new(50, 0))).IsHighlighter);
        Assert.Equal(AnnotationKind.Pencil, Drag(EditorTool.Pencil, new(0, 0), new(50, 0))!.Kind);
        Assert.Equal(AnnotationKind.Blur, Drag(EditorTool.Blur, new(0, 0), new(50, 50))!.Kind);
        Assert.Equal(AnnotationKind.Pixelate, Drag(EditorTool.Pixelate, new(0, 0), new(50, 50))!.Kind);
        Assert.Equal(AnnotationKind.Invert, Drag(EditorTool.Invert, new(0, 0), new(50, 50))!.Kind);
    }

    [Fact]
    public void Shift_makes_squares_and_circles()
    {
        var square = Drag(EditorTool.Rectangle, new(10, 10), new(110, 40), shift: true)!;
        Assert.Equal(new RectD(10, 10, 100, 100), square.Bounds);
        var circle = Drag(EditorTool.Ellipse, new(100, 100), new(40, 90), shift: true)!;
        Assert.Equal(new RectD(40, 40, 60, 60), circle.Bounds);
    }

    [Fact]
    public void Shift_snaps_lines_and_arrows_to_45_degrees()
    {
        var horizontal = (LineAnnotation)Drag(EditorTool.Line, new(0, 0), new(100, 8), shift: true)!;
        Assert.Equal(0, horizontal.End.Y, 6);
        var diagonal = (LineAnnotation)Drag(EditorTool.Arrow, new(0, 0), new(100, 80), shift: true)!;
        Assert.Equal(diagonal.End.X, diagonal.End.Y, 6);
    }

    [Fact]
    public void Alt_draws_from_the_centre()
    {
        var box = Drag(EditorTool.Rectangle, new(100, 100), new(130, 120), alt: true)!;
        Assert.Equal(new RectD(70, 80, 60, 40), box.Bounds);
        var line = (LineAnnotation)Drag(EditorTool.Line, new(100, 100), new(130, 100), alt: true)!;
        Assert.Equal(new PointD(70, 100), line.Start);
    }

    [Fact]
    public void A_click_without_a_drag_creates_nothing_and_cancel_discards_the_drawing()
    {
        Assert.Null(Drag(EditorTool.Rectangle, new(10, 10), new(11, 11)));
        Assert.Null(Drag(EditorTool.Line, new(10, 10), new(11, 10)));

        _controller.Begin(EditorTool.Pencil, new(0, 0), _properties);
        _controller.Update(new(40, 40), false, false);
        Assert.NotNull(_controller.Preview);
        _controller.Cancel();
        Assert.False(_controller.IsDrawing);
        Assert.Null(_controller.Preview);
        Assert.Null(_controller.Complete());
    }

    [Fact]
    public void Freehand_points_closer_than_a_pixel_are_dropped()
    {
        _controller.Begin(EditorTool.Pencil, new(0, 0), _properties);
        for (var i = 1; i <= 100; i++) _controller.Update(new(i * 0.1, 0), false, false);
        var stroke = (StrokeAnnotation)_controller.Complete()!;
        Assert.InRange(stroke.Points.Length, 2, 12);
    }
}

public class UndoRedoTests
{
    private readonly EditorDocument _document = new(new SelectionEditor(new ScreenRect(0, 0, 1000, 1000)));
    private readonly UndoRedoService _history;

    public UndoRedoTests()
    {
        _document.RegionEditor.Set(new ScreenRect(100, 100, 400, 300));
        _history = new UndoRedoService(_document);
    }

    private static ShapeAnnotation Box() => new() { Rect = new RectD(0, 0, 10, 10) };

    [Fact]
    public void Creating_and_deleting_can_be_undone_and_redone()
    {
        var box = Box();
        Assert.True(_history.Run("Add", () => _document.Annotations.Add(box)));
        Assert.True(_history.Run("Delete", () => _document.Annotations.Remove(new HashSet<Guid> { box.Id })));
        Assert.Empty(_document.Annotations);

        Assert.True(_history.Undo());
        Assert.Same(box, Assert.Single(_document.Annotations));
        Assert.True(_history.Undo());
        Assert.Empty(_document.Annotations);
        Assert.False(_history.Undo());

        Assert.True(_history.Redo());
        Assert.True(_history.Redo());
        Assert.Empty(_document.Annotations);
        Assert.False(_history.CanRedo);
    }

    [Fact]
    public void An_operation_that_changes_nothing_leaves_no_history_entry()
    {
        Assert.False(_history.Run("Nothing", () => { }));
        Assert.False(_history.CanUndo);
    }

    [Fact]
    public void A_new_edit_discards_the_redo_history()
    {
        _history.Run("Add", () => _document.Annotations.Add(Box()));
        _history.Undo();
        _history.Run("Add other", () => _document.Annotations.Add(Box()));
        Assert.False(_history.CanRedo);
    }

    [Fact]
    public void A_drag_is_a_single_history_entry()
    {
        var box = Box();
        _history.Run("Add", () => _document.Annotations.Add(box));

        _history.BeginInteractive();
        for (var i = 1; i <= 300; i++) _document.Annotations.Replace(box.Move(i, i));
        Assert.True(_history.CommitInteractive("Move"));
        Assert.Equal(2, _history.UndoCount);

        _history.Undo();
        Assert.Equal(box.Bounds, _document.Annotations[0].Bounds);
        _history.Redo();
        Assert.Equal(box.Bounds.Offset(300, 300), _document.Annotations[0].Bounds);
    }

    [Fact]
    public void A_cancelled_drag_restores_the_document_and_records_nothing()
    {
        var box = Box();
        _history.Run("Add", () => _document.Annotations.Add(box));
        _history.BeginInteractive();
        _document.Annotations.Replace(box.Move(50, 50));
        _history.CancelInteractive();
        Assert.Same(box, _document.Annotations[0]);
        Assert.Equal(1, _history.UndoCount);
    }

    [Fact]
    public void Repeated_changes_of_the_same_property_merge_until_sealed()
    {
        var box = Box();
        _history.Run("Add", () => _document.Annotations.Add(box));
        for (var i = 1; i <= 20; i++)
            _history.Run("Change thickness", () => _document.Annotations.Replace(box with { StrokeThickness = i }), "property.thickness");
        Assert.Equal(2, _history.UndoCount);

        _history.SealMerge();
        _history.Run("Change thickness", () => _document.Annotations.Replace(box with { StrokeThickness = 40 }), "property.thickness");
        Assert.Equal(3, _history.UndoCount);

        _history.Undo();
        Assert.Equal(20, _document.Annotations[0].StrokeThickness);
        _history.Undo();
        Assert.Equal(box.StrokeThickness, _document.Annotations[0].StrokeThickness);
    }

    [Fact]
    public void The_capture_region_and_the_step_counter_are_part_of_the_history()
    {
        var before = _document.Region;
        _history.Run("Region", () => _document.RegionEditor.Set(new ScreenRect(0, 0, 50, 50)));
        _history.Run("Step", () => _document.NextStep = 7);
        _history.Undo();
        Assert.Equal(1, _document.NextStep);
        _history.Undo();
        Assert.Equal(before, _document.Region);
        _history.Redo();
        Assert.Equal(new ScreenRect(0, 0, 50, 50), _document.Region);
    }

    [Fact]
    public void Clearing_all_annotations_is_undoable()
    {
        _history.Run("Add", () => _document.Annotations.AddRange([Box(), Box(), Box()]));
        _history.Run("Clear", _document.Annotations.Clear);
        Assert.Empty(_document.Annotations);
        _history.Undo();
        Assert.Equal(3, _document.Annotations.Count);
    }

    [Fact]
    public void The_history_is_bounded()
    {
        var history = new UndoRedoService(_document, capacity: 5);
        for (var i = 0; i < 20; i++) history.Run("Add", () => _document.Annotations.Add(Box()));
        Assert.Equal(5, history.UndoCount);
    }

    [Fact]
    public void Commands_can_be_executed_directly()
    {
        var before = _document.Capture();
        var after = before with { NextStep = 9 };
        _history.Execute(new StateChangeCommand("Set step", before, after));
        Assert.Equal(9, _document.NextStep);
        Assert.Equal("Set step", _history.NextUndoName);
        _history.Undo();
        Assert.Equal(1, _document.NextStep);
    }
}

public class SelectionServiceTests
{
    [Fact]
    public void Selects_toggles_and_prunes()
    {
        var annotations = new AnnotationCollection();
        var a = new ShapeAnnotation();
        var b = new ShapeAnnotation();
        annotations.AddRange([a, b]);
        var selection = new AnnotationSelectionService(annotations);
        var changes = 0;
        selection.Changed += () => changes++;

        selection.Select(a.Id);
        Assert.Same(a, selection.Single);
        selection.Toggle(b.Id);
        Assert.Equal(2, selection.Count);
        Assert.Null(selection.Single);
        selection.Toggle(a.Id);
        Assert.Same(b, selection.Single);

        selection.SelectAll();
        Assert.Equal([a, b], selection.Items());

        annotations.Remove(new HashSet<Guid> { a.Id });
        selection.Prune();
        Assert.Same(b, selection.Single);
        Assert.True(selection.Clear());
        Assert.False(selection.Clear());
        Assert.True(changes >= 5);
    }
}

public class StepCounterTests
{
    [Fact]
    public void Deleting_a_marker_closes_the_gap_when_renumbering_is_on()
    {
        var annotations = new AnnotationCollection();
        var steps = Enumerable.Range(1, 5).Select(n => new StepAnnotation { Number = n }).ToArray();
        annotations.AddRange(steps);
        annotations.Remove(new HashSet<Guid> { steps[1].Id, steps[3].Id });

        var next = StepCounter.Renumber(annotations, [2, 4], nextStep: 6);
        Assert.Equal([1, 2, 3], annotations.Cast<StepAnnotation>().Select(s => s.Number));
        Assert.Equal(4, next);
    }

    [Fact]
    public void Nothing_deleted_means_nothing_changes()
    {
        var annotations = new AnnotationCollection();
        annotations.Add(new StepAnnotation { Number = 3 });
        var version = annotations.Version;
        Assert.Equal(4, StepCounter.Renumber(annotations, [], 4));
        Assert.Equal(version, annotations.Version);
    }
}

public class ToolPropertiesTests
{
    [Fact]
    public void Each_tool_keeps_its_own_properties()
    {
        var service = new ToolPropertiesService(new EditorSettings());
        service.Set(EditorTool.Arrow, service.Get(EditorTool.Arrow) with { Thickness = 9, Color = new Rgba(0, 255, 0) });
        Assert.Equal(9, service.Get(EditorTool.Arrow).Thickness);
        Assert.Equal(3, service.Get(EditorTool.Rectangle).Thickness);
        Assert.Equal(new Rgba(0xE5, 0x48, 0x4D), service.Get(EditorTool.Rectangle).Color);
    }

    [Fact]
    public void Properties_are_persisted_only_when_remembering_is_enabled()
    {
        var settings = new EditorSettings();
        var service = new ToolPropertiesService(settings);
        Assert.True(service.Set(EditorTool.Pencil, service.Get(EditorTool.Pencil) with { Thickness = 7 }));
        Assert.False(service.Set(EditorTool.Pencil, service.Get(EditorTool.Pencil)));
        Assert.Equal(7, new ToolPropertiesService(settings).Get(EditorTool.Pencil).Thickness);

        var forgetful = new EditorSettings { RememberToolProperties = false };
        Assert.False(new ToolPropertiesService(forgetful).Set(EditorTool.Pencil, new ToolProperties { Thickness = 7 }));
        Assert.Empty(forgetful.ToolProperties);
    }

    [Fact]
    public void Defaults_come_from_the_settings_and_redaction_starts_opaque_black()
    {
        var settings = new EditorSettings
        {
            DefaultAnnotationColor = "#00FF00", DefaultStrokeThickness = 6, DefaultTextSize = 30, DefaultHighlighterOpacity = 0.25,
            DefaultBlurIntensity = 20, DefaultPixelSize = 16,
        };
        var service = new ToolPropertiesService(settings);
        Assert.Equal(new Rgba(0, 255, 0), service.Get(EditorTool.Line).Color);
        Assert.Equal(6, service.Get(EditorTool.Line).Thickness);
        Assert.Equal(30, service.Get(EditorTool.Text).FontSize);
        Assert.Equal(0.25, service.Get(EditorTool.Highlighter).Opacity);
        Assert.Equal(20, service.Get(EditorTool.Blur).BlurIntensity);
        Assert.Equal(16, service.Get(EditorTool.Pixelate).PixelSize);

        var redaction = service.Get(EditorTool.FilledRectangle);
        Assert.Equal(Rgba.Black, redaction.Color);
        Assert.Equal(1, redaction.Opacity);
    }

    [Fact]
    public void Values_are_clamped_to_sane_ranges()
    {
        var p = new ToolProperties { Thickness = 900, Opacity = 0, FontSize = 1, BlurIntensity = 0, StepSize = 5000, FontFamily = " " }.Normalized();
        Assert.Equal(ToolLimits.MaxThickness, p.Thickness);
        Assert.Equal(0.05, p.Opacity);
        Assert.Equal(ToolLimits.MinFontSize, p.FontSize);
        Assert.Equal(ToolLimits.MinEffect, p.BlurIntensity);
        Assert.Equal(ToolLimits.MaxStepSize, p.StepSize);
        Assert.Equal(TextAnnotation.DefaultFontFamily, p.FontFamily);
    }

    [Fact]
    public void Properties_round_trip_through_annotations()
    {
        var p = new ToolProperties
        {
            Color = new Rgba(1, 2, 3), SecondaryColor = new Rgba(4, 5, 6), Thickness = 8, Opacity = 0.6, CornerRadius = 12,
            FontSize = 33, Bold = true, Italic = true, Underline = true, Alignment = TextAlignmentMode.Right, Arrowhead = ArrowheadStyle.Open,
            BlurIntensity = 21, PixelSize = 9, StepSize = 44, StepShape = StepShape.RoundedSquare,
        };
        Annotation[] items =
        [
            new ShapeAnnotation(), new ShapeAnnotation { StrokeThickness = 0, FillColor = Rgba.Black }, new LineAnnotation { IsArrow = true },
            new StrokeAnnotation(), new TextAnnotation(), new StepAnnotation(), new EffectAnnotation(),
            new EffectAnnotation { Effect = AnnotationKind.Pixelate },
        ];
        foreach (var item in items)
        {
            var tool = EditorToolInfo.ToolFor(item);
            var applied = ToolPropertyMapper.Apply(item, p);
            var read = ToolPropertyMapper.FromAnnotation(applied, new ToolProperties());
            var flags = EditorToolInfo.Properties(tool);
            if (flags.HasFlag(ToolPropertyFlags.Color)) Assert.Equal(p.Color, read.Color);
            if (flags.HasFlag(ToolPropertyFlags.SecondaryColor)) Assert.Equal(p.SecondaryColor, read.SecondaryColor);
            if (flags.HasFlag(ToolPropertyFlags.Thickness)) Assert.Equal(p.Thickness, read.Thickness);
            if (flags.HasFlag(ToolPropertyFlags.Opacity)) Assert.Equal(p.Opacity, read.Opacity);
            if (flags.HasFlag(ToolPropertyFlags.CornerRadius)) Assert.Equal(p.CornerRadius, read.CornerRadius);
            if (flags.HasFlag(ToolPropertyFlags.Font)) Assert.Equal((p.FontSize, p.Bold, p.Italic, p.Underline, p.Alignment), (read.FontSize, read.Bold, read.Italic, read.Underline, read.Alignment));
            if (flags.HasFlag(ToolPropertyFlags.Arrowhead)) Assert.Equal(p.Arrowhead, read.Arrowhead);
            if (flags.HasFlag(ToolPropertyFlags.BlurIntensity)) Assert.Equal(p.BlurIntensity, read.BlurIntensity);
            if (flags.HasFlag(ToolPropertyFlags.PixelSize)) Assert.Equal(p.PixelSize, read.PixelSize);
            if (flags.HasFlag(ToolPropertyFlags.StepSize)) Assert.Equal((p.StepSize, p.StepShape), (read.StepSize, read.StepShape));
            Assert.Equal(item.Id, applied.Id);
        }
    }

    [Fact]
    public void A_filled_shape_stays_filled_when_its_properties_change()
    {
        var redaction = new ShapeAnnotation { StrokeThickness = 0, FillColor = Rgba.Black };
        var changed = (ShapeAnnotation)ToolPropertyMapper.Apply(redaction, new ToolProperties { Color = Rgba.White, Thickness = 9 });
        Assert.Equal(Rgba.White, changed.FillColor);
        Assert.Equal(0, changed.StrokeThickness);
        Assert.Equal(EditorTool.FilledRectangle, EditorToolInfo.ToolFor(changed));
    }
}

public class ShortcutManagerTests
{
    [Fact]
    public void Default_shortcuts_do_not_collide_within_a_context()
    {
        var duplicates = ShortcutCatalog.All.Where(d => !d.IsFixed)
            .GroupBy(d => (d.Context, HotkeyGesture.Parse(d.DefaultGesture)))
            .Where(g => g.Count() > 1)
            .Select(g => string.Join(" / ", g.Select(d => d.Id)));
        Assert.Empty(duplicates);
        Assert.All(ShortcutCatalog.All.Where(d => !d.IsFixed), d => Assert.False(HotkeyGesture.Parse(d.DefaultGesture).IsEmpty));
    }

    [Fact]
    public void Every_context_and_every_tool_has_shortcuts()
    {
        var contexts = ShortcutCatalog.All.Select(d => d.Context).ToHashSet();
        Assert.Superset(
            new HashSet<ShortcutContext>
            {
                ShortcutContext.Capture, ShortcutContext.Editing, ShortcutContext.AnnotationSelection, ShortcutContext.RegionAdjustment,
                ShortcutContext.TextEditing, ShortcutContext.StepCounter, ShortcutContext.PinnedScreenshot,
            }, contexts);
        var manager = new ShortcutManager();
        Assert.All(EditorToolInfo.All, tool => Assert.False(manager.Gesture(EditorToolInfo.ShortcutId(tool)).IsEmpty));
    }

    [Theory]
    [InlineData("V", "tool.Select")]
    [InlineData("M", "tool.MoveRegion")]
    [InlineData("Shift+R", "tool.FilledRectangle")]
    [InlineData("Shift+B", "tool.Pixelate")]
    [InlineData("Ctrl+Shift+Z", ShortcutIds.Undo + "!")]
    [InlineData("Ctrl+Y", ShortcutIds.RedoAlternative)]
    [InlineData("Enter", ShortcutIds.Confirm)]
    [InlineData("F2", ShortcutIds.Pin)]
    [InlineData("Ctrl+Alt+S", ShortcutIds.CopyAndSave)]
    [InlineData("Ctrl+Shift+Delete", ShortcutIds.ClearAll)]
    [InlineData("Shift+Plus", ShortcutIds.OpacityUp)]
    public void Editing_defaults_follow_the_specification(string keys, string expected)
    {
        var id = new ShortcutManager().Resolve(HotkeyGesture.Parse(keys), [ShortcutContext.Editing]);
        Assert.Equal(expected.TrimEnd('!') == ShortcutIds.Undo ? ShortcutIds.Redo : expected, id);
    }

    [Fact]
    public void The_same_key_means_different_things_in_different_contexts()
    {
        var manager = new ShortcutManager();
        var escape = HotkeyGesture.Parse("Escape");
        Assert.Equal(ShortcutIds.TextCancel, manager.Resolve(escape, [ShortcutContext.TextEditing]));
        Assert.Equal(ShortcutIds.Deselect, manager.Resolve(escape, [ShortcutContext.AnnotationSelection, ShortcutContext.Editing]));
        Assert.Equal(ShortcutIds.Cancel, manager.Resolve(escape, [ShortcutContext.Editing]));
        Assert.Equal(ShortcutIds.PinClose, manager.Resolve(escape, [ShortcutContext.PinnedScreenshot]));

        var r = HotkeyGesture.Parse("R");
        Assert.Equal(ShortcutIds.CaptureRectangle, manager.Resolve(r, [ShortcutContext.Capture]));
        Assert.Equal("tool.Rectangle", manager.Resolve(r, [ShortcutContext.Editing]));
        // While text is being typed a letter is not a shortcut at all.
        Assert.Null(manager.Resolve(r, [ShortcutContext.TextEditing]));
    }

    [Fact]
    public void The_most_specific_context_wins_and_step_shortcuts_exist_only_in_their_context()
    {
        var manager = new ShortcutManager();
        var ctrlUp = HotkeyGesture.Parse("Ctrl+Up");
        Assert.Equal(ShortcutIds.StepIncrease, manager.Resolve(ctrlUp, [ShortcutContext.StepCounter, ShortcutContext.Editing]));
        Assert.Null(manager.Resolve(ctrlUp, [ShortcutContext.AnnotationSelection, ShortcutContext.Editing]));
        Assert.Null(manager.Resolve(HotkeyGesture.None, [ShortcutContext.Editing]));
    }

    [Fact]
    public void A_conflicting_shortcut_in_the_same_context_is_refused()
    {
        var manager = new ShortcutManager();
        var conflict = manager.Set("tool.Pencil", HotkeyGesture.Parse("L"));
        Assert.Equal("tool.Line", conflict!.Value.Other.Id);
        Assert.Equal(HotkeyGesture.Parse("P"), manager.Gesture("tool.Pencil"));
        Assert.NotNull(manager.FindConflict("tool.Pencil", HotkeyGesture.Parse("L")));
        Assert.Null(manager.FindConflict("tool.Line", HotkeyGesture.Parse("L")));
    }

    [Fact]
    public void The_same_shortcut_is_allowed_in_another_context()
    {
        var manager = new ShortcutManager();
        Assert.Null(manager.Set(ShortcutIds.PinClose, HotkeyGesture.Parse("V")));
        Assert.Equal("tool.Select", manager.Resolve(HotkeyGesture.Parse("V"), [ShortcutContext.Editing]));
        Assert.Equal(ShortcutIds.PinClose, manager.Resolve(HotkeyGesture.Parse("V"), [ShortcutContext.PinnedScreenshot]));
    }

    [Fact]
    public void Shortcuts_can_be_changed_removed_and_restored()
    {
        var overrides = new Dictionary<string, string>();
        var manager = new ShortcutManager(overrides);
        var changes = 0;
        manager.Changed += () => changes++;

        Assert.Null(manager.Set("tool.Pencil", HotkeyGesture.Parse("Ctrl+P")));
        Assert.Equal("Ctrl+P", overrides["tool.Pencil"]);
        Assert.True(manager.IsCustomized("tool.Pencil"));
        Assert.Null(manager.Resolve(HotkeyGesture.Parse("P"), [ShortcutContext.Editing]));

        manager.Remove("tool.Line");
        Assert.Equal("", overrides["tool.Line"]);
        Assert.True(manager.Gesture("tool.Line").IsEmpty);
        Assert.Null(manager.Resolve(HotkeyGesture.Parse("L"), [ShortcutContext.Editing]));

        Assert.Null(manager.Reset("tool.Pencil"));
        Assert.False(overrides.ContainsKey("tool.Pencil"));
        Assert.Equal(HotkeyGesture.Parse("P"), manager.Gesture("tool.Pencil"));

        manager.ResetAll();
        Assert.Empty(overrides);
        Assert.Equal("tool.Line", manager.Resolve(HotkeyGesture.Parse("L"), [ShortcutContext.Editing]));
        Assert.Equal(4, changes);
    }

    [Fact]
    public void A_default_that_was_taken_meanwhile_cannot_be_restored_over_it()
    {
        var manager = new ShortcutManager();
        manager.Set("tool.Pencil", HotkeyGesture.Parse("Ctrl+P"));
        manager.Set("tool.Line", HotkeyGesture.Parse("P"));
        Assert.Equal("tool.Line", manager.Reset("tool.Pencil")!.Value.Other.Id);
        Assert.Equal(HotkeyGesture.Parse("Ctrl+P"), manager.Gesture("tool.Pencil"));
    }

    [Fact]
    public void Persisted_changes_are_applied_on_load_and_win_over_defaults()
    {
        var manager = new ShortcutManager(new Dictionary<string, string> { ["tool.Pencil"] = "L", ["tool.Arrow"] = "", ["unknown"] = "X", ["tool.Text"] = "not a key" });
        Assert.Equal("tool.Pencil", manager.Resolve(HotkeyGesture.Parse("L"), [ShortcutContext.Editing]));
        Assert.True(manager.Gesture("tool.Line").IsEmpty);
        Assert.Null(manager.Resolve(HotkeyGesture.Parse("A"), [ShortcutContext.Editing]));
        Assert.True(manager.Gesture("tool.Text").IsEmpty);
    }

    [Fact]
    public void Arrow_key_actions_are_listed_but_cannot_be_remapped()
    {
        var manager = new ShortcutManager();
        var move = manager.Definitions.Single(d => d.Id == "selection.move");
        Assert.True(move.IsFixed);
        Assert.Equal("Arrow keys", manager.Display(move.Id));
        Assert.Null(manager.Set(move.Id, HotkeyGesture.Parse("M")));
        Assert.Null(manager.Resolve(HotkeyGesture.Parse("M"), [ShortcutContext.AnnotationSelection]));
    }

    [Fact]
    public void Search_matches_names_and_key_combinations()
    {
        var manager = new ShortcutManager();
        Assert.Contains(manager.Search("undo"), d => d.Id == ShortcutIds.Undo);
        Assert.Contains(manager.Search("ctrl+shift+s"), d => d.Id == ShortcutIds.SaveAs);
        Assert.Contains(manager.Search("Ctrl + ]"), d => d.Id == ShortcutIds.BringForward);
        Assert.Empty(manager.Search("no such thing"));
        Assert.Equal(manager.Definitions.Count, manager.Search(" ").Count());
    }

    [Fact]
    public void Shortcuts_are_displayed_with_symbols_and_platform_modifier_names()
    {
        var manager = new ShortcutManager();
        Assert.Equal("Ctrl+]", manager.Display(ShortcutIds.BringForward));
        Assert.Equal("Cmd+Shift+]", manager.Gesture(ShortcutIds.BringToFront).ToDisplayString(mac: true));
        Assert.Equal("Shift++", manager.Display(ShortcutIds.OpacityUp));
        Assert.Equal("Esc", manager.Display(ShortcutIds.Cancel));
        Assert.Equal("Arrow (A)", manager.Describe("Arrow", "tool.Arrow"));
        manager.Remove("tool.Arrow");
        Assert.Equal("Arrow", manager.Describe("Arrow", "tool.Arrow"));
    }

    [Theory]
    [InlineData("Esc", "Escape")]
    [InlineData("ctrl+=", "Ctrl+Plus")]
    [InlineData("Ctrl+[", "Ctrl+BracketLeft")]
    [InlineData("shift+-", "Shift+Minus")]
    [InlineData("Backspace", "Backspace")]
    public void The_editor_keys_parse(string text, string expected) => Assert.Equal(expected, HotkeyGesture.Parse(text).ToString());
}

public class ToolbarPlacementTests
{
    [Fact]
    public void The_toolbar_goes_below_the_selection_right_aligned()
    {
        var layout = ToolbarPlacement.Compute(new RectD(200, 100, 600, 300), 400, 40, 300, 36, 1920, 1080);
        Assert.True(layout.Outside);
        Assert.Equal(400, layout.ToolbarX);
        Assert.Equal(500, layout.PanelX);
        Assert.Equal(408, layout.PanelY);
        Assert.Equal(452, layout.ToolbarY);
    }

    [Fact]
    public void Without_room_below_it_goes_above()
    {
        var layout = ToolbarPlacement.Compute(new RectD(200, 600, 600, 470), 400, 40, 0, 0, 1920, 1080);
        Assert.True(layout.Outside);
        Assert.Equal(552, layout.ToolbarY);
    }

    [Fact]
    public void Without_room_on_either_side_it_goes_inside_the_bottom_edge()
    {
        var layout = ToolbarPlacement.Compute(new RectD(0, 0, 1920, 1080), 400, 40, 300, 36, 1920, 1080);
        Assert.False(layout.Outside);
        Assert.Equal(1080 - 8 - 40, layout.ToolbarY);
        Assert.InRange(layout.PanelY, 8, layout.ToolbarY - 36);
        Assert.Equal(1920 - 400 - 8, layout.ToolbarX);
    }

    [Fact]
    public void It_never_leaves_the_screen()
    {
        var narrow = ToolbarPlacement.Compute(new RectD(10, 100, 50, 50), 400, 40, 0, 0, 1920, 1080);
        Assert.Equal(8, narrow.ToolbarX);
        var tooWide = ToolbarPlacement.Compute(new RectD(10, 100, 50, 50), 3000, 40, 0, 0, 1920, 1080);
        Assert.Equal(8, tooWide.ToolbarX);
    }

    [Fact]
    public void A_docked_toolbar_is_centred_at_the_chosen_edge()
    {
        var top = ToolbarPlacement.ComputeDocked(true, 400, 40, 300, 36, 1920, 1080);
        Assert.Equal((760, 28, 810, 76), (top.ToolbarX, top.ToolbarY, top.PanelX, top.PanelY));
        var bottom = ToolbarPlacement.ComputeDocked(false, 400, 40, 300, 36, 1920, 1080);
        Assert.Equal(1080 - 28 - 40, bottom.ToolbarY);
        Assert.True(bottom.PanelY < bottom.ToolbarY);
    }
}

public class EditorSettingsTests
{
    [Fact]
    public void Defaults_match_the_specification()
    {
        var editor = new AppSettings().Editor;
        Assert.True(editor.Enabled);
        Assert.True(editor.CloseAfterCopy);
        Assert.True(editor.CloseAfterSave);
        Assert.Equal(EditorToolInfo.All, editor.VisibleTools);
        Assert.Equal(1, editor.StepStartNumber);
        Assert.Equal(AppSettings.CurrentSchemaVersion, new AppSettings().SchemaVersion);
    }

    [Fact]
    public void Broken_values_are_repaired()
    {
        var settings = new AppSettings
        {
            Editor = new EditorSettings
            {
                DefaultTool = (EditorTool)99, LastTool = EditorTool.Eyedropper, IconSize = (ToolbarIconSize)7, DefaultAnnotationColor = "nope",
                DefaultStrokeThickness = double.NaN, DefaultTextSize = 9999, DefaultHighlighterOpacity = -1, StepStartNumber = -5,
                VisibleTools = [EditorTool.Arrow, EditorTool.Arrow, (EditorTool)42],
                RecentColors = ["#FF0000", "nope", "#FF0000"],
                ToolProperties = { ["Nonsense"] = new StoredToolProperties(), ["Arrow"] = new StoredToolProperties() },
            },
        }.Normalize();

        var e = settings.Editor;
        Assert.Equal(EditorTool.Select, e.DefaultTool);
        Assert.Equal(EditorTool.Select, e.LastTool);
        Assert.Equal(ToolbarIconSize.Medium, e.IconSize);
        Assert.Equal(EditorSettings.DefaultColor, e.DefaultAnnotationColor);
        Assert.Equal(3, e.DefaultStrokeThickness);
        Assert.Equal(ToolLimits.MaxFontSize, e.DefaultTextSize);
        Assert.Equal(0.05, e.DefaultHighlighterOpacity);
        Assert.Equal(0, e.StepStartNumber);
        Assert.Equal([EditorTool.Arrow], e.VisibleTools);
        Assert.Equal(["#FF0000"], e.RecentColors);
        Assert.Equal(["Arrow"], e.ToolProperties.Keys);
    }

    [Fact]
    public void The_move_tool_sits_next_to_the_selection_tool_and_draws_nothing()
    {
        Assert.Equal(EditorTool.MoveRegion, EditorToolInfo.All[Array.IndexOf(EditorToolInfo.All, EditorTool.Select) + 1]);
        Assert.Equal(ToolGroup.Selection, EditorToolInfo.Group(EditorTool.MoveRegion));
        Assert.Equal(ToolPropertyFlags.None, EditorToolInfo.Properties(EditorTool.MoveRegion));
        Assert.Equal("Move capture region", EditorToolInfo.Label(EditorTool.MoveRegion));
        Assert.False(DrawingToolController.IsDragTool(EditorTool.MoveRegion));
    }

    [Fact]
    public void A_toolbar_stored_before_the_move_tool_existed_gets_it_once()
    {
        var settings = new AppSettings { SchemaVersion = 3, Editor = { VisibleTools = [EditorTool.Arrow, EditorTool.Select, EditorTool.Blur] } }.Normalize();
        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.Equal([EditorTool.Arrow, EditorTool.Select, EditorTool.MoveRegion, EditorTool.Blur], settings.Editor.VisibleTools);

        // Hiding the tool afterwards is respected.
        settings.Editor.VisibleTools.Remove(EditorTool.MoveRegion);
        Assert.DoesNotContain(EditorTool.MoveRegion, settings.Normalize().Editor.VisibleTools);

        // Without the selection tool to sit next to, it goes to the end.
        var hidden = new AppSettings { SchemaVersion = 3, Editor = { VisibleTools = [EditorTool.Arrow] } }.Normalize();
        Assert.Equal([EditorTool.Arrow, EditorTool.MoveRegion], hidden.Editor.VisibleTools);
    }

    [Fact]
    public void An_empty_toolbar_is_refilled_and_missing_sections_are_created()
    {
        var settings = new AppSettings { Editor = null!, Shortcuts = new ShortcutSettings { Custom = null! } }.Normalize();
        Assert.NotNull(settings.Editor);
        Assert.NotNull(settings.Shortcuts.Custom);
        settings.Editor.VisibleTools = [];
        settings.Normalize();
        Assert.Equal(EditorToolInfo.All, settings.Editor.VisibleTools);
    }

    [Fact]
    public void Recent_colours_keep_the_latest_first_without_duplicates()
    {
        var editor = new EditorSettings();
        Assert.True(editor.RememberColor(new Rgba(1, 1, 1)));
        Assert.True(editor.RememberColor(new Rgba(2, 2, 2)));
        Assert.False(editor.RememberColor(new Rgba(2, 2, 2)));
        Assert.True(editor.RememberColor(new Rgba(1, 1, 1)));
        Assert.Equal(["#010101", "#020202"], editor.RecentColors);
        for (var i = 0; i < 30; i++) editor.RememberColor(new Rgba((byte)i, 9, 9));
        Assert.Equal(EditorSettings.MaxRecentColors, editor.RecentColors.Count);
    }
}
