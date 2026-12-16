using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Snipnova.Application.ViewModels;
using Snipnova.Core.Capture;
using Snipnova.Core.Geometry;
using Snipnova.Core.Selection;

namespace Snipnova.Desktop.Controls;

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
    private static readonly Typeface LabelTypeface = new(FontFamily.Default, FontStyle.Normal, FontWeight.Medium);
    private static readonly IBrush LabelBackground = new SolidColorBrush(Color.FromArgb(0xE6, 0x1B, 0x1B, 0x21)).ToImmutable();
    private static readonly IPen CrosshairPen = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), 1, new DashStyle([4, 4], 0)).ToImmutable();
    private static readonly IPen HandlePen = new Pen(Brushes.White, 1.5).ToImmutable();
    private static readonly IPen MagnifierGridPen = new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1).ToImmutable();

    private CaptureOverlayViewModel? _session;
    private IBrush _dimBrush = Brushes.Transparent;
    private IBrush _accentBrush = Brushes.White;
    private IPen _accentPen = new Pen(Brushes.White, 1.5);

    public Bitmap? Image { get; set; }
    public ScreenRect MonitorFrameRect { get; set; }
    public Func<nint, IImage?>? IconProvider { get; set; }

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

        var focusFrame = session.Mode == CaptureMode.Rectangle ? session.Editor.Selection : session.Highlight;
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
            context.DrawRectangle(null, _accentPen, focus.Inflate(0.75));
        }

        var pointerHere = session.PointerKnown && MonitorFrameRect.Contains(session.Pointer);

        if (session.Mode == CaptureMode.Rectangle)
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

                if (session.Settings.Capture.EnableMagnifier) DrawMagnifier(context, image, session.Pointer, p, full);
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
        var p = ToFrame(e.GetPosition(this));
        if (e.ClickCount >= 2)
        {
            _session.OnDoubleClick(p);
            return;
        }

        e.Pointer.Capture(this);
        _session.OnPointerPressed(p);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _session?.OnPointerMoved(ToFrame(e.GetPosition(this)));
        UpdateCursor();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
        _session?.OnPointerReleased(ToFrame(e.GetPosition(this)));
        UpdateCursor();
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

    private void DrawMagnifier(DrawingContext context, Bitmap image, ScreenPoint framePoint, Point surfacePoint, Rect full)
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
        var position = new FormattedText($"{framePoint.X}, {framePoint.Y}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, LabelTypeface, 11, Brushes.White);
        var label = new Rect(x, y + size + 4, position.Width + 12, position.Height + 4);
        context.DrawRectangle(LabelBackground, null, label, 5, 5);
        context.DrawText(position, new Point(label.X + 6, label.Y + 2));
    }

    private static string Shorten(string title) => title.Length <= 48 ? title : string.Concat(title.AsSpan(0, 47), "…");
}
