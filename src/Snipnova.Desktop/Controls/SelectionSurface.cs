using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Snipnova.Application.Editing;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Selection;
using Snipnova.Infrastructure.Editing;

namespace Snipnova.Desktop.Controls;

/// <summary>
/// Draws the annotations of an editing session with Skia, straight onto the canvas the window is rendered to.
/// The operation runs on the render thread, so it only holds immutable snapshots.
/// </summary>
internal sealed class AnnotationDrawOperation(
    Rect bounds, SkiaAnnotationRenderer renderer, SKImage? source, Annotation[] annotations, Annotation? preview, Guid? hidden,
    double scaleX, double scaleY, ScreenRect monitorFrameRect) : ICustomDrawOperation
{
    public Rect Bounds { get; } = bounds;

    public bool HitTest(Point p) => false;

    public bool Equals(ICustomDrawOperation? other) => false;

    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
        using var lease = feature.Lease();
        var canvas = lease.SkCanvas;
        canvas.Save();
        // From here on one unit is one frame pixel. On a scaled display the canvas is already scaled the other
        // way, so annotations land on physical pixels exactly as they will in the exported image.
        canvas.Scale((float)scaleX, (float)scaleY);
        canvas.Translate(-monitorFrameRect.X, -monitorFrameRect.Y);
        renderer.Render(canvas, source, annotations, preview, hidden);
        canvas.Restore();
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// Draws one monitor's part of the frozen desktop with the dimming, selection, highlight, crosshair and
/// magnifier on top, and forwards pointer input (converted to frame pixels) to the session view model.
/// Everything is drawn in a single immediate-mode pass; there are no child controls to lay out.
/// </summary>
public sealed class SelectionSurface : Control
{
    private static readonly Cursor CrossCursor = new(StandardCursorType.Cross);
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);
    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor HorizontalCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor VerticalCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor DiagonalDownCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor DiagonalUpCursor = new(StandardCursorType.TopRightCorner);
    private static readonly Cursor ArrowCursor = new(StandardCursorType.Arrow);
    private static readonly Cursor TextCursor = new(StandardCursorType.Ibeam);
    private static readonly IBrush HandleFill = Brushes.White;
    private static readonly Typeface LabelTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);
    private static readonly IBrush LabelBackground = new SolidColorBrush(Color.FromArgb(0xE6, 0x1B, 0x1B, 0x21)).ToImmutable();
    private static readonly IPen CrosshairPen = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), 1, new DashStyle([4, 4], 0)).ToImmutable();
    private static readonly IPen HandlePen = new Pen(Brushes.White, 1.5).ToImmutable();
    private static readonly IPen MagnifierGridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1).ToImmutable();

    private CaptureOverlayViewModel? _session;
    private IBrush _dimBrush = Brushes.Transparent;
    private IBrush _accentBrush = Brushes.White;
    private IPen _accentPen = new Pen(Brushes.White, 1.5);
    private IPen _dashedPen = new Pen(Brushes.White, 1);
    private IBrush _marqueeBrush = Brushes.Transparent;

    public Bitmap? Image { get; set; }
    public ScreenRect MonitorFrameRect { get; set; }
    /// <summary>Called while drawing, so it must return at once: null when the icon is not there yet.</summary>
    public Func<nint, IImage?>? IconProvider { get; set; }
    /// <summary>Draws the annotations; shared by all surfaces of a session so effect caches are computed once.</summary>
    public SkiaAnnotationRenderer? Renderer { get; set; }
    /// <summary>The whole frozen desktop, which blur, pixelation and inversion sample from.</summary>
    public SKImage? Source { get; set; }

    public CaptureOverlayViewModel? Session
    {
        get => _session;
        set
        {
            if (_session is not null) _session.VisualChanged -= OnVisualChanged;
            _session = value;
            if (value is null) return;
            value.VisualChanged += OnVisualChanged;
            _dimBrush = new SolidColorBrush(Colors.Black, value.Settings.Capture.OverlayOpacity).ToImmutable();
            var accent = Color.TryParse(value.Settings.Appearance.AccentColor, out var c) ? c : Colors.White;
            _accentBrush = new SolidColorBrush(accent).ToImmutable();
            _accentPen = new Pen(_accentBrush, 1.5).ToImmutable();
            _dashedPen = new Pen(_accentBrush, 1, new DashStyle([4, 3], 0)).ToImmutable();
            _marqueeBrush = new SolidColorBrush(accent, 0.12).ToImmutable();
            UpdateCursor();
        }
    }

    public override void Render(DrawingContext context)
    {
        var session = _session;
        var image = Image;
        if (session is null || image is null) return;

        var full = new Rect(Bounds.Size);
        context.DrawImage(image, new Rect(image.Size), full);

        var focusFrame = session.FocusRect;
        var editor = session.Annotator;
        var focus = focusFrame.IsEmpty ? default : ToSurface(focusFrame);
        var visibleFocus = focus.Intersect(full);

        if (visibleFocus.Width <= 0 || visibleFocus.Height <= 0)
        {
            context.FillRectangle(_dimBrush, full);
        }
        else
        {
            // Four bands around the focus area; the area itself stays undimmed.
            context.FillRectangle(_dimBrush, new Rect(0, 0, full.Width, visibleFocus.Top));
            context.FillRectangle(_dimBrush, new Rect(0, visibleFocus.Bottom, full.Width, full.Height - visibleFocus.Bottom));
            context.FillRectangle(_dimBrush, new Rect(0, visibleFocus.Top, visibleFocus.Left, visibleFocus.Height));
            context.FillRectangle(_dimBrush, new Rect(visibleFocus.Right, visibleFocus.Top, full.Width - visibleFocus.Right, visibleFocus.Height));
            if (editor is not null) DrawAnnotations(context, editor, visibleFocus);
            context.DrawRectangle(null, _accentPen, focus.Inflate(0.75));
        }

        var pointerHere = session.PointerKnown && MonitorFrameRect.Contains(session.Pointer);

        if (editor is not null)
        {
            DrawSelectionAdorners(context, editor);
            var regionDrag = editor.Interaction == EditorInteraction.Region;
            if (!regionDrag && (editor.IsRegionMode || editor.ActiveTool == EditorTool.Select)) DrawHandles(context, focus);
            if (session.Settings.Capture.ShowDimensions && (regionDrag || editor.IsRegionMode))
                DrawLabel(context, $"{focusFrame.Width} × {focusFrame.Height}", null, focus, full);
            if (pointerHere && session.MagnifierEnabled && editor.WantsMagnifier)
                DrawMagnifier(context, image, session.Pointer, FrameToSurfacePoint(session.Pointer), full, session.PointerColor.ToHex());
        }
        else if (session.Mode == CaptureMode.Rectangle)
        {
            if (session.Editor.HasSelection)
            {
                if (!session.Editor.IsDragging) DrawHandles(context, focus);
                if (session.Settings.Capture.ShowDimensions)
                    DrawLabel(context, $"{focusFrame.Width} × {focusFrame.Height}", null, focus, full);
            }

            if (pointerHere && (!session.Editor.HasSelection || session.Editor.IsDragging))
            {
                var p = FrameToSurfacePoint(session.Pointer);
                if (session.Settings.Capture.ShowCrosshair && !session.Editor.IsDragging)
                {
                    context.DrawLine(CrosshairPen, new Point(0, p.Y), new Point(full.Width, p.Y));
                    context.DrawLine(CrosshairPen, new Point(p.X, 0), new Point(p.X, full.Height));
                }

                if (session.MagnifierEnabled) DrawMagnifier(context, image, session.Pointer, p, full, session.PointerColor.ToHex());
            }
        }
        else if (!focusFrame.IsEmpty && visibleFocus.Width > 0)
        {
            var text = session.HoveredWindow is { } w
                ? $"{(w.AppName.Length > 0 ? w.AppName : "Window")}  ·  {Shorten(w.Title)}  ·  {focusFrame.Width} × {focusFrame.Height}"
                : $"{focusFrame.Width} × {focusFrame.Height}";
            var icon = session.HoveredWindow is { } hovered ? IconProvider?.Invoke(hovered.Handle) : null;
            DrawLabel(context, text, icon, focus, full);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_session is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        _session.OnPointerPressed(ToFrame(e.GetPosition(this)), Modifiers(e.KeyModifiers), e.ClickCount);
        UpdateCursor();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _session?.OnPointerMoved(ToFrame(e.GetPosition(this)), Modifiers(e.KeyModifiers));
        UpdateCursor();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        _session?.OnPointerReleased(ToFrame(e.GetPosition(this)), Modifiers(e.KeyModifiers));
        UpdateCursor();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // The wheel only adjusts a drawing property while a drawing tool is active; otherwise it is left alone.
        if (_session?.Annotator is { } editor && editor.OnWheel(e.Delta.Y)) e.Handled = true;
    }

    private static PointerModifiers Modifiers(KeyModifiers modifiers)
    {
        var result = PointerModifiers.None;
        if (modifiers.HasFlag(KeyModifiers.Shift)) result |= PointerModifiers.Shift;
        if (modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta)) result |= PointerModifiers.Control;
        if (modifiers.HasFlag(KeyModifiers.Alt)) result |= PointerModifiers.Alt;
        return result;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _session?.OnPointerLeft();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Session = null;
    }

    private void OnVisualChanged() => InvalidateVisual();

    private ScreenPoint ToFrame(Point p) => CoordinateMapper.SurfaceToFrame(p.X, p.Y, Bounds.Width, Bounds.Height, MonitorFrameRect);

    private Rect ToSurface(ScreenRect r)
    {
        var (x, y, w, h) = CoordinateMapper.FrameToSurface(r, Bounds.Width, Bounds.Height, MonitorFrameRect);
        return new Rect(x, y, w, h);
    }

    private Point FrameToSurfacePoint(ScreenPoint p)
    {
        var (x, y, w, h) = CoordinateMapper.FrameToSurface(new ScreenRect(p.X, p.Y, 1, 1), Bounds.Width, Bounds.Height, MonitorFrameRect);
        return new Point(x + w / 2, y + h / 2);
    }

    private void UpdateCursor()
    {
        if (_session is null) return;
        if (_session.Annotator is { } editor)
        {
            Cursor = editor.Cursor switch
            {
                EditorCursor.Cross => CrossCursor,
                EditorCursor.Move => MoveCursor,
                EditorCursor.SizeHorizontal => HorizontalCursor,
                EditorCursor.SizeVertical => VerticalCursor,
                EditorCursor.SizeDiagonalDown => DiagonalDownCursor,
                EditorCursor.SizeDiagonalUp => DiagonalUpCursor,
                EditorCursor.Hand => HandCursor,
                EditorCursor.Text => TextCursor,
                _ => ArrowCursor,
            };
            return;
        }

        Cursor = _session.Mode != CaptureMode.Rectangle
            ? HandCursor
            : _session.HoverHandle switch
            {
                SelectionHandle.Move => MoveCursor,
                SelectionHandle.East or SelectionHandle.West => HorizontalCursor,
                SelectionHandle.North or SelectionHandle.South => VerticalCursor,
                SelectionHandle.NorthWest or SelectionHandle.SouthEast => DiagonalDownCursor,
                SelectionHandle.NorthEast or SelectionHandle.SouthWest => DiagonalUpCursor,
                _ => CrossCursor,
            };
    }

    /// <summary>Queues the annotations for drawing, clipped to the capture region just like the exported image.</summary>
    private void DrawAnnotations(DrawingContext context, ScreenshotEditorViewModel editor, Rect clip)
    {
        if (Renderer is not { } renderer || MonitorFrameRect.IsEmpty) return;
        var annotations = editor.Document.Annotations.Snapshot();
        var preview = editor.Drawing.Preview;
        if (annotations.Length == 0 && preview is null) return;

        using (context.PushClip(clip))
        {
            context.Custom(new AnnotationDrawOperation(
                new Rect(Bounds.Size), renderer, Source, annotations, preview, editor.HiddenAnnotation,
                Bounds.Width / MonitorFrameRect.Width, Bounds.Height / MonitorFrameRect.Height, MonitorFrameRect));
        }
    }

    /// <summary>Selection boxes, handles and the selection rectangle. These are editor chrome and never part of an export.</summary>
    private void DrawSelectionAdorners(DrawingContext context, ScreenshotEditorViewModel editor)
    {
        if (editor.Marquee is { } marquee)
        {
            var box = ToSurface(marquee);
            context.DrawRectangle(_marqueeBrush, _dashedPen, box);
        }

        if (editor.Selection.IsEmpty) return;
        var selected = editor.Selection.Items();
        var single = selected.Count == 1;
        foreach (var annotation in selected)
        {
            if (annotation is LineAnnotation line)
            {
                if (!single) context.DrawLine(_dashedPen, ToSurface(line.Start), ToSurface(line.End));
                else
                {
                    DrawHandle(context, ToSurface(line.Start));
                    DrawHandle(context, ToSurface(line.End));
                }

                continue;
            }

            var b = annotation.Bounds;
            var c = b.Center;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(ToSurface(new PointD(b.X, b.Y).RotateAround(c, annotation.Rotation)), false);
                g.LineTo(ToSurface(new PointD(b.Right, b.Y).RotateAround(c, annotation.Rotation)));
                g.LineTo(ToSurface(new PointD(b.Right, b.Bottom).RotateAround(c, annotation.Rotation)));
                g.LineTo(ToSurface(new PointD(b.X, b.Bottom).RotateAround(c, annotation.Rotation)));
                g.EndFigure(true);
            }

            context.DrawGeometry(null, _dashedPen, geometry);
            if (!single) continue;

            if (annotation.SupportsRotation)
            {
                var top = ToSurface(AnnotationHitTestService.HandlePosition(annotation, AnnotationHandle.North, 0));
                var knob = ToSurface(AnnotationHitTestService.HandlePosition(annotation, AnnotationHandle.Rotate, editor.RotateHandleOffset));
                context.DrawLine(_accentPen, top, knob);
                context.DrawEllipse(_accentBrush, HandlePen, knob, 4.5, 4.5);
            }

            foreach (var handle in AnnotationHitTestService.BoxHandles)
                DrawHandle(context, ToSurface(AnnotationHitTestService.HandlePosition(annotation, handle, 0)));
        }
    }

    private void DrawHandle(DrawingContext context, Point p) =>
        context.DrawRectangle(HandleFill, _accentPen, new Rect(p.X - 3.5, p.Y - 3.5, 7, 7), 1.5, 1.5);

    private Point ToSurface(PointD p)
    {
        if (MonitorFrameRect.IsEmpty) return default;
        return new Point(
            (p.X - MonitorFrameRect.X) * Bounds.Width / MonitorFrameRect.Width,
            (p.Y - MonitorFrameRect.Y) * Bounds.Height / MonitorFrameRect.Height);
    }

    private Rect ToSurface(RectD r)
    {
        var topLeft = ToSurface(new PointD(r.X, r.Y));
        var bottomRight = ToSurface(new PointD(r.Right, r.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    private void DrawHandles(DrawingContext context, Rect r)
    {
        const double radius = 4;
        ReadOnlySpan<Point> points =
        [
            r.TopLeft, r.TopRight, r.BottomLeft, r.BottomRight,
            new(r.Center.X, r.Top), new(r.Center.X, r.Bottom), new(r.Left, r.Center.Y), new(r.Right, r.Center.Y),
        ];
        foreach (var p in points) context.DrawEllipse(_accentBrush, HandlePen, p, radius, radius);
    }

    private static void DrawLabel(DrawingContext context, string text, IImage? icon, Rect anchor, Rect full)
    {
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, 12, Brushes.White);
        const double padX = 8, padY = 4, iconSize = 16;
        var iconSpace = icon is null ? 0 : iconSize + 6;
        var width = formatted.Width + padX * 2 + iconSpace;
        var height = Math.Max(formatted.Height, iconSize) + padY * 2;

        // Above the area when there is room, otherwise inside its top-left corner.
        var x = Math.Clamp(anchor.Left, 4, Math.Max(4, full.Width - width - 4));
        var y = anchor.Top - height - 6;
        if (y < 4) y = Math.Max(4, anchor.Top) + 6;
        y = Math.Min(y, Math.Max(4, full.Height - height - 4));

        var box = new Rect(x, y, width, height);
        context.DrawRectangle(LabelBackground, null, box, 6, 6);
        if (icon is not null)
            context.DrawImage(icon, new Rect(icon.Size), new Rect(x + padX, y + (height - iconSize) / 2, iconSize, iconSize));
        context.DrawText(formatted, new Point(x + padX + iconSpace, y + (height - formatted.Height) / 2));
    }

    private void DrawMagnifier(DrawingContext context, Bitmap image, ScreenPoint framePoint, Point surfacePoint, Rect full, string hex)
    {
        const int cells = 15;       // source pixels per side
        const double cell = 8;      // drawn size of one source pixel
        const double size = cells * cell;
        const double offset = 20;

        // Keep the loupe on screen by flipping it to the other side of the pointer near edges.
        var x = surfacePoint.X + offset;
        var y = surfacePoint.Y + offset;
        if (x + size + 4 > full.Width) x = surfacePoint.X - offset - size;
        if (y + size + 26 > full.Height) y = surfacePoint.Y - offset - size - 22;
        var box = new Rect(x, y, size, size);

        var half = cells / 2;
        var source = new Rect(framePoint.X - MonitorFrameRect.X - half, framePoint.Y - MonitorFrameRect.Y - half, cells, cells);

        using (context.PushClip(new RoundedRect(box, 8)))
        {
            context.FillRectangle(Brushes.Black, box);
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                context.DrawImage(image, source, box);
            for (var i = 1; i < cells; i++)
            {
                context.DrawLine(MagnifierGridPen, new Point(x + i * cell, y), new Point(x + i * cell, y + size));
                context.DrawLine(MagnifierGridPen, new Point(x, y + i * cell), new Point(x + size, y + i * cell));
            }

            context.DrawRectangle(null, _accentPen, new Rect(x + half * cell, y + half * cell, cell, cell));
        }

        context.DrawRectangle(null, HandlePen, box, 8, 8);
        var position = new FormattedText($"{framePoint.X}, {framePoint.Y}  ·  {hex}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, 11, Brushes.White);
        var label = new Rect(x, y + size + 4, position.Width + 12, position.Height + 4);
        context.DrawRectangle(LabelBackground, null, label, 5, 5);
        context.DrawText(position, new Point(label.X + 6, label.Y + 2));
    }

    private static string Shorten(string title) => title.Length <= 48 ? title : string.Concat(title.AsSpan(0, 47), "…");
}
