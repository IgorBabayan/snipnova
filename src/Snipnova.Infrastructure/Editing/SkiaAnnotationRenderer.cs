using SkiaSharp;
using Snipnova.Application.Abstractions;
using Snipnova.Core.Editing;
using Snipnova.Core.Geometry;
using Snipnova.Core.Imaging;

namespace Snipnova.Infrastructure.Editing;

/// <summary>Resolves font family names and keeps the typefaces that were already loaded.</summary>
public sealed class SkiaFontService : IFontService
{
    private static readonly Dictionary<(string Family, bool Bold, bool Italic), SKTypeface> Typefaces = [];
    private static readonly Lazy<string[]> Installed = new(() =>
    {
        var names = SKFontManager.Default.FontFamilies.Where(n => !string.IsNullOrWhiteSpace(n) && n[0] != '.' && n[0] != '@')
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase);
        return [TextAnnotation.DefaultFontFamily, .. names];
    });

    public IReadOnlyList<string> Families => Installed.Value;

    public string Resolve(string family) => ResolveFamily(family);

    /// <summary>The name of an installed family: the requested one, or the system's default when it is missing.</summary>
    public static string ResolveFamily(string? family) => Typeface(family, false, false).FamilyName;

    public static SKTypeface Typeface(string? family, bool bold, bool italic)
    {
        var name = string.IsNullOrWhiteSpace(family) || family == TextAnnotation.DefaultFontFamily ? "" : family;
        lock (Typefaces)
        {
            if (Typefaces.TryGetValue((name, bold, italic), out var cached)) return cached;
            var style = new SKFontStyle(bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            SKTypeface? typeface = null;
            if (name.Length > 0) typeface = SKFontManager.Default.MatchFamily(name, style);
            // "Default" is the interface font of the system, which every platform resolves differently.
            typeface ??= OperatingSystem.IsWindows() ? SKFontManager.Default.MatchFamily("Segoe UI", style) : null;
            typeface ??= SKFontManager.Default.MatchFamily(null, style) ?? SKTypeface.Default;
            return Typefaces[(name, bold, italic)] = typeface;
        }
    }
}

/// <summary>
/// Draws annotations with Skia. The same code paints the live editor and the exported image, so what the user
/// sees is what is written. Freehand paths and the results of blur and pixelation are cached per annotation;
/// annotations are immutable, so a cached result stays valid for as long as the same instance is drawn.
/// </summary>
public sealed class SkiaAnnotationRenderer : ITextMeasurer, IDisposable
{
    private const int CacheLimit = 48;
    private const float TextPadX = 4, TextPadY = 2;

    private static readonly float[] InvertMatrix =
    [
        -1, 0, 0, 0, 1,
        0, -1, 0, 0, 1,
        0, 0, -1, 0, 1,
        0, 0, 0, 1, 0,
    ];

    private readonly Dictionary<Annotation, CacheEntry<SKPath>> _paths = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Annotation, CacheEntry<SKImage>> _effects = new(ReferenceEqualityComparer.Instance);
    private readonly SKPaint _paint = new() { IsAntialias = true };
    private readonly Lock _gate = new();
    private int _generation;
    private bool _disposed;

    private sealed class CacheEntry<T>(T value)
    {
        public T Value { get; } = value;
        public int Generation { get; set; }
    }

    /// <summary>Number of cached blur and pixelation results; exposed for tests.</summary>
    public int CachedEffects => _effects.Count;

    /// <summary>
    /// Draws the annotations bottom to top in frame coordinates. <paramref name="source"/> is the untouched
    /// screenshot the effects sample from. <paramref name="preview"/> is an annotation that is still being
    /// drawn; <paramref name="hidden"/> is skipped (the text that is being edited in place).
    /// </summary>
    public void Render(SKCanvas canvas, SKImage? source, IReadOnlyList<Annotation> annotations, Annotation? preview = null, Guid? hidden = null)
    {
        lock (_gate)
        {
            if (_disposed) return;
            _generation++;
            for (var i = 0; i < annotations.Count; i++)
                if (annotations[i].Id != hidden) Draw(canvas, source, annotations[i], cache: true);
            // A preview changes on every pointer move; caching it would only fill the cache with garbage.
            if (preview is not null) Draw(canvas, source, preview, cache: false);
            Trim(_paths);
            Trim(_effects);
        }
    }

    public (double Width, double Height) Measure(TextAnnotation text) => MeasureText(text);

    public static (double Width, double Height) MeasureText(TextAnnotation text)
    {
        using var font = CreateFont(text);
        var (width, height, _) = Layout(text.Text, font);
        return (width, height);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var entry in _paths.Values) entry.Value.Dispose();
            foreach (var entry in _effects.Values) entry.Value.Dispose();
            _paths.Clear();
            _effects.Clear();
            _paint.Dispose();
        }
    }

    private void Draw(SKCanvas canvas, SKImage? source, Annotation annotation, bool cache)
    {
        var bounds = annotation.Bounds;
        var rotated = annotation.Rotation != 0;
        if (rotated)
        {
            canvas.Save();
            canvas.RotateDegrees((float)annotation.Rotation, (float)bounds.Center.X, (float)bounds.Center.Y);
        }

        switch (annotation)
        {
            case StrokeAnnotation stroke: DrawStroke(canvas, stroke, cache); break;
            case LineAnnotation line: DrawLine(canvas, line); break;
            case ShapeAnnotation shape: DrawShape(canvas, shape); break;
            case TextAnnotation text: DrawText(canvas, text); break;
            case StepAnnotation step: DrawStep(canvas, step); break;
            case EffectAnnotation effect when source is not null: DrawEffect(canvas, source, effect, cache); break;
        }

        if (rotated) canvas.Restore();
    }

    private static SKColor Color(Rgba color, double opacity) =>
        new(color.R, color.G, color.B, (byte)Math.Clamp(Math.Round(color.A * opacity), 0, 255));

    private SKPaint StrokePaint(Annotation a, SKStrokeCap cap = SKStrokeCap.Round)
    {
        _paint.Reset();
        _paint.IsAntialias = true;
        _paint.Style = SKPaintStyle.Stroke;
        _paint.StrokeWidth = (float)a.StrokeThickness;
        _paint.StrokeCap = cap;
        _paint.StrokeJoin = SKStrokeJoin.Round;
        _paint.Color = Color(a.StrokeColor, a.Opacity);
        return _paint;
    }

    private SKPaint FillPaint(Rgba color, double opacity)
    {
        _paint.Reset();
        _paint.IsAntialias = true;
        _paint.Style = SKPaintStyle.Fill;
        _paint.Color = Color(color, opacity);
        return _paint;
    }

    private void DrawStroke(SKCanvas canvas, StrokeAnnotation stroke, bool cache)
    {
        var points = stroke.Points;
        if (points.Length == 0) return;
        if (points.Length == 1)
        {
            canvas.DrawCircle((float)points[0].X, (float)points[0].Y, (float)stroke.StrokeThickness / 2, FillPaint(stroke.StrokeColor, stroke.Opacity));
            return;
        }

        // The highlighter is a flat marker: square ends, and one pass however often the stroke crosses itself.
        var paint = StrokePaint(stroke, stroke.IsHighlighter ? SKStrokeCap.Butt : SKStrokeCap.Round);
        if (!cache)
        {
            using var temporary = BuildPath(points);
            canvas.DrawPath(temporary, paint);
            return;
        }

        if (!_paths.TryGetValue(stroke, out var entry)) _paths[stroke] = entry = new CacheEntry<SKPath>(BuildPath(points));
        entry.Generation = _generation;
        canvas.DrawPath(entry.Value, paint);
    }

    /// <summary>Joins the points with quadratic curves through their midpoints, which smooths the corners of mouse input.</summary>
    private static SKPath BuildPath(PointD[] points)
    {
        var path = new SKPath();
        path.MoveTo((float)points[0].X, (float)points[0].Y);
        for (var i = 1; i < points.Length - 1; i++)
        {
            var p = points[i];
            var next = points[i + 1];
            path.QuadTo((float)p.X, (float)p.Y, (float)((p.X + next.X) / 2), (float)((p.Y + next.Y) / 2));
        }

        path.LineTo((float)points[^1].X, (float)points[^1].Y);
        return path;
    }

    private void DrawLine(SKCanvas canvas, LineAnnotation line)
    {
        SKPoint start = new((float)line.Start.X, (float)line.Start.Y), end = new((float)line.End.X, (float)line.End.Y);
        if (!line.IsArrow)
        {
            canvas.DrawLine(start, end, StrokePaint(line));
            return;
        }

        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.5f) return;
        var ux = dx / length;
        var uy = dy / length;
        var thickness = (float)line.StrokeThickness;
        var head = MathF.Min(MathF.Max(10, thickness * 4), length * 0.6f);
        var half = head * 0.45f;
        var both = line.Arrowhead == ArrowheadStyle.Double;

        if (line.Arrowhead == ArrowheadStyle.Open)
        {
            canvas.DrawLine(start, end, StrokePaint(line));
            using var wings = new SKPath();
            wings.MoveTo(end.X - ux * head - uy * half, end.Y - uy * head + ux * half);
            wings.LineTo(end);
            wings.LineTo(end.X - ux * head + uy * half, end.Y - uy * head - ux * half);
            canvas.DrawPath(wings, StrokePaint(line));
            return;
        }

        // The shaft stops inside the head so its round cap does not blunt the tip.
        var inset = head * 0.7f;
        var shaftEnd = new SKPoint(end.X - ux * inset, end.Y - uy * inset);
        var shaftStart = both ? new SKPoint(start.X + ux * inset, start.Y + uy * inset) : start;
        if (!both || length > inset * 2) canvas.DrawLine(shaftStart, shaftEnd, StrokePaint(line, SKStrokeCap.Butt));
        if (!both) canvas.DrawCircle(start, thickness / 2, FillPaint(line.StrokeColor, line.Opacity));

        using var heads = new SKPath();
        AddHead(heads, end, ux, uy, head, half);
        if (both) AddHead(heads, start, -ux, -uy, head, half);
        canvas.DrawPath(heads, FillPaint(line.StrokeColor, line.Opacity));

        static void AddHead(SKPath path, SKPoint tip, float ux, float uy, float head, float half)
        {
            path.MoveTo(tip);
            path.LineTo(tip.X - ux * head - uy * half, tip.Y - uy * head + ux * half);
            path.LineTo(tip.X - ux * head + uy * half, tip.Y - uy * head - ux * half);
            path.Close();
        }
    }

    private void DrawShape(SKCanvas canvas, ShapeAnnotation shape)
    {
        var rect = ToRect(shape.Rect);
        var radius = (float)Math.Min(shape.CornerRadius, Math.Min(shape.Rect.Width, shape.Rect.Height) / 2);
        if (shape.FillColor is { } fill) DrawOutline(FillPaint(fill, shape.Opacity));
        if (shape.StrokeThickness > 0) DrawOutline(StrokePaint(shape));

        void DrawOutline(SKPaint paint)
        {
            if (shape.IsEllipse) canvas.DrawOval(rect, paint);
            else if (radius > 0) canvas.DrawRoundRect(rect, radius, radius, paint);
            else
            {
                // Axis-aligned rectangles get crisp edges, which also guarantees a redaction covers whole pixels.
                paint.IsAntialias = shape.Rotation != 0;
                canvas.DrawRect(rect, paint);
            }
        }
    }

    private static SKFont CreateFont(TextAnnotation text) =>
        new(SkiaFontService.Typeface(text.FontFamily, text.Bold, text.Italic), (float)text.FontSize) { Subpixel = true, Edging = SKFontEdging.Antialias };

    private static (float Width, float Height, float LineHeight) Layout(string text, SKFont font)
    {
        var lineHeight = font.Spacing;
        float width = 0;
        var lines = 1;
        var start = 0;
        var span = text.AsSpan();
        for (var i = 0; i <= span.Length; i++)
        {
            if (i < span.Length && span[i] != '\n') continue;
            width = MathF.Max(width, font.MeasureText(span[start..i].TrimEnd('\r')));
            if (i < span.Length) lines++;
            start = i + 1;
        }

        // An empty text still occupies a caret-wide line, so a new annotation has a visible box.
        return (MathF.Ceiling(Math.Max(width, font.Size * 0.5f) + TextPadX * 2), MathF.Ceiling(lines * lineHeight + TextPadY * 2), lineHeight);
    }

    private void DrawText(SKCanvas canvas, TextAnnotation text)
    {
        using var font = CreateFont(text);
        var (width, height, lineHeight) = Layout(text.Text, font);
        var x = (float)text.Position.X;
        var y = (float)text.Position.Y;
        if (text.FillColor is { } background)
            canvas.DrawRoundRect(new SKRect(x, y, x + width, y + height), 3, 3, FillPaint(background, text.Opacity));

        var paint = FillPaint(text.StrokeColor, text.Opacity);
        var metrics = font.Metrics;
        var baseline = y + TextPadY - metrics.Ascent;
        var span = text.Text.AsSpan();
        var start = 0;
        for (var i = 0; i <= span.Length; i++)
        {
            if (i < span.Length && span[i] != '\n') continue;
            var line = span[start..i].TrimEnd('\r');
            start = i + 1;
            if (line.Length > 0)
            {
                var lineWidth = font.MeasureText(line);
                var lineX = text.Alignment switch
                {
                    TextAlignmentMode.Center => x + (width - lineWidth) / 2,
                    TextAlignmentMode.Right => x + width - TextPadX - lineWidth,
                    _ => x + TextPadX,
                };
                canvas.DrawText(line.ToString(), lineX, baseline, font, paint);
                if (text.Underline)
                {
                    var thickness = metrics.UnderlineThickness is > 0 and var t ? t : MathF.Max(1, font.Size / 14);
                    var offset = metrics.UnderlinePosition is > 0 and var u ? u : font.Size * 0.12f;
                    canvas.DrawRect(new SKRect(lineX, baseline + offset, lineX + lineWidth, baseline + offset + thickness), paint);
                }
            }

            baseline += lineHeight;
        }
    }

    private void DrawStep(SKCanvas canvas, StepAnnotation step)
    {
        var rect = ToRect(step.Bounds);
        var fill = FillPaint(step.FillColor ?? step.StrokeColor, step.Opacity);
        if (step.Shape == StepShape.Circle) canvas.DrawOval(rect, fill);
        else canvas.DrawRoundRect(rect, (float)step.Size * 0.22f, (float)step.Size * 0.22f, fill);

        var label = step.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // Numbers with more digits shrink so they stay inside the marker.
        var size = (float)step.Size * (label.Length <= 1 ? 0.56f : label.Length == 2 ? 0.48f : 0.38f);
        using var font = new SKFont(SkiaFontService.Typeface(null, bold: true, italic: false), size) { Subpixel = true, Edging = SKFontEdging.Antialias };
        var width = font.MeasureText(label, out var inkBounds);
        var paint = FillPaint(step.StrokeColor, step.Opacity);
        canvas.DrawText(label, rect.MidX - width / 2, rect.MidY - inkBounds.MidY, font, paint);
    }

    private void DrawEffect(SKCanvas canvas, SKImage source, EffectAnnotation effect, bool cache)
    {
        var area = SKRectI.Intersect(SKRectI.Round(ToRect(effect.Rect)), new SKRectI(0, 0, source.Width, source.Height));
        if (area.Width <= 0 || area.Height <= 0) return;

        SKImage image;
        if (cache && _effects.TryGetValue(effect, out var entry))
        {
            entry.Generation = _generation;
            image = entry.Value;
        }
        else
        {
            // Every effect is computed into an image of its own. The target canvas may belong to the GPU and draw
            // later, so it must never be handed the screenshot's pixels, which are released with the session.
            image = effect.Effect switch
            {
                AnnotationKind.Pixelate => Pixelate(source, area, effect.Intensity),
                AnnotationKind.Invert => Invert(source, area),
                _ => Blur(source, area, effect.Intensity),
            };
            if (cache) _effects[effect] = new CacheEntry<SKImage>(image) { Generation = _generation };
        }

        canvas.Save();
        canvas.ClipRect(area);
        // Pixelation is stored at one pixel per block and blown up here; nearest sampling keeps the blocks hard.
        var block = effect.Effect == AnnotationKind.Pixelate ? BlockSize(effect.Intensity) : 1;
        canvas.DrawImage(image, new SKRect(area.Left, area.Top, area.Left + image.Width * block, area.Top + image.Height * block),
            new SKSamplingOptions(SKFilterMode.Nearest));
        canvas.Restore();
        if (!cache) image.Dispose();
    }

    private static int BlockSize(double intensity) => Math.Max(2, (int)Math.Round(intensity));

    private static SKImage Blur(SKImage source, SKRectI area, double intensity)
    {
        var sigma = (float)Math.Max(1, intensity * 0.6);
        using var surface = SKSurface.Create(new SKImageInfo(area.Width, area.Height, SKColorType.Bgra8888, SKAlphaType.Opaque))
            ?? throw new InvalidOperationException("Could not allocate the blur surface.");
        var canvas = surface.Canvas;
        canvas.Translate(-area.Left, -area.Top);
        // The pixels just outside the area take part in the blur, so its edge does not look cut off; only that
        // margin is read, never the whole screenshot.
        var margin = (int)MathF.Ceiling(sigma * 3);
        var read = SKRectI.Intersect(SKRectI.Inflate(area, margin, margin), new SKRectI(0, 0, source.Width, source.Height));
        using var filter = SKImageFilter.CreateBlur(sigma, sigma);
        using var paint = new SKPaint { ImageFilter = filter };
        canvas.DrawImage(source, read, read, new SKSamplingOptions(SKFilterMode.Linear), paint);
        return surface.Snapshot();
    }

    private static SKImage Invert(SKImage source, SKRectI area)
    {
        using var surface = SKSurface.Create(new SKImageInfo(area.Width, area.Height, SKColorType.Bgra8888, SKAlphaType.Opaque))
            ?? throw new InvalidOperationException("Could not allocate the inversion surface.");
        using var filter = SKColorFilter.CreateColorMatrix(InvertMatrix);
        using var paint = new SKPaint { ColorFilter = filter };
        surface.Canvas.DrawImage(source, area, new SKRect(0, 0, area.Width, area.Height), new SKSamplingOptions(SKFilterMode.Nearest), paint);
        return surface.Snapshot();
    }

    private static SKImage Pixelate(SKImage source, SKRectI area, double intensity)
    {
        var block = BlockSize(intensity);
        var columns = Math.Max(1, (area.Width + block - 1) / block);
        var rows = Math.Max(1, (area.Height + block - 1) / block);
        using var surface = SKSurface.Create(new SKImageInfo(columns, rows, SKColorType.Bgra8888, SKAlphaType.Opaque))
            ?? throw new InvalidOperationException("Could not allocate the pixelation surface.");
        // Each block becomes the average of the pixels it covers.
        var covered = new SKRect(area.Left, area.Top, area.Left + columns * block, area.Top + rows * block);
        surface.Canvas.DrawImage(source, covered, new SKRect(0, 0, columns, rows), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return surface.Snapshot();
    }

    private void Trim<T>(Dictionary<Annotation, CacheEntry<T>> cache) where T : IDisposable
    {
        if (cache.Count <= CacheLimit) return;
        foreach (var (key, entry) in cache.ToArray())
        {
            if (entry.Generation == _generation) continue;
            entry.Value.Dispose();
            cache.Remove(key);
        }
    }

    private static SKRect ToRect(RectD r) => new((float)r.X, (float)r.Y, (float)r.Right, (float)r.Bottom);
}

public sealed class SkiaTextMeasurer : ITextMeasurer
{
    public (double Width, double Height) Measure(TextAnnotation text) => SkiaAnnotationRenderer.MeasureText(text);
}

/// <summary>Produces the final image: the capture region of the screenshot with the annotations drawn into it.</summary>
public sealed class SkiaAnnotationFlattener : IAnnotationFlattener
{
    public PixelBuffer Flatten(PixelBuffer frame, ScreenRect region, IReadOnlyList<Annotation> annotations)
    {
        var area = region.Intersect(new ScreenRect(0, 0, frame.Width, frame.Height));
        // The crop is a copy, so the screenshot the editor works on is never written to.
        var result = frame.Crop(area);
        if (annotations.Count == 0) return result;

        try
        {
            var alpha = frame.IsOpaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
            using var surface = SKSurface.Create(new SKImageInfo(result.Width, result.Height, SKColorType.Bgra8888, alpha), result.Pointer, result.Stride)
                ?? throw new InvalidOperationException("Could not create the drawing surface for the screenshot.");
            using var pixmap = new SKPixmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, alpha), frame.Pointer, frame.Stride);
            using var source = SKImage.FromPixels(pixmap);
            using var renderer = new SkiaAnnotationRenderer();

            var canvas = surface.Canvas;
            // Annotations live in frame coordinates; whatever reaches outside the region is clipped by the surface.
            canvas.Translate(-area.X, -area.Y);
            renderer.Render(canvas, source, annotations);
            canvas.Flush();
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
