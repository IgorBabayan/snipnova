namespace Snipnova.Core.Editing;

public enum AnnotationKind
{
    Pencil,
    Highlighter,
    Line,
    Arrow,
    Rectangle,
    Ellipse,
    Text,
    Step,
    Blur,
    Pixelate,
    Invert,
}

public enum ArrowheadStyle
{
    Filled,
    Open,
    Double,
}

public enum TextAlignmentMode
{
    Left,
    Center,
    Right,
}

public enum StepShape
{
    Circle,
    RoundedSquare,
}

/// <summary>
/// One editable object on top of the screenshot. Annotations are immutable: every change produces a new
/// instance, so the document, the undo history and the render thread can share them without copying or
/// locking. Coordinates are frame pixels, which keeps annotations aligned when the capture region changes.
/// The z-index of an annotation is its position in the <see cref="AnnotationCollection"/>.
/// </summary>
public abstract record Annotation
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Rgba StrokeColor { get; init; } = new(0xE5, 0x48, 0x4D);
    /// <summary>Null means "not filled".</summary>
    public Rgba? FillColor { get; init; }
    public double StrokeThickness { get; init; } = 3;
    /// <summary>0..1, multiplied with the alpha of the colours.</summary>
    public double Opacity { get; init; } = 1;
    /// <summary>Clockwise degrees around the centre of <see cref="Bounds"/>.</summary>
    public double Rotation { get; init; }

    public abstract AnnotationKind Kind { get; }
    /// <summary>The box around the annotation before <see cref="Rotation"/> is applied.</summary>
    public abstract RectD Bounds { get; }
    public virtual bool SupportsRotation => false;
    /// <summary>True when the annotation is resized by its eight box handles; lines use their two end points instead.</summary>
    public virtual bool HasBoxHandles => true;

    public abstract Annotation Move(double dx, double dy);
    /// <summary>Returns a copy that fills <paramref name="bounds"/>.</summary>
    public abstract Annotation WithBounds(RectD bounds);

    /// <summary>A copy with a new identity, as needed for duplicate and paste.</summary>
    public Annotation Duplicate() => this with { Id = Guid.NewGuid() };
}

/// <summary>A freehand stroke drawn with the pencil or the highlighter.</summary>
public sealed record StrokeAnnotation : Annotation
{
    private readonly PointD[] _points = [];
    private RectD _bounds;

    public bool IsHighlighter { get; init; }

    /// <summary>The array is owned by the annotation and must not be modified after it was assigned.</summary>
    public PointD[] Points
    {
        get => _points;
        init
        {
            _points = value;
            _bounds = ComputeBounds(value);
        }
    }

    public override AnnotationKind Kind => IsHighlighter ? AnnotationKind.Highlighter : AnnotationKind.Pencil;
    public override RectD Bounds => _bounds;
    public override bool SupportsRotation => true;

    public override Annotation Move(double dx, double dy)
    {
        var moved = new PointD[_points.Length];
        for (var i = 0; i < moved.Length; i++) moved[i] = new PointD(_points[i].X + dx, _points[i].Y + dy);
        return this with { Points = moved };
    }

    public override Annotation WithBounds(RectD bounds)
    {
        var old = _bounds;
        var sx = old.Width > 0 ? bounds.Width / old.Width : 1;
        var sy = old.Height > 0 ? bounds.Height / old.Height : 1;
        var scaled = new PointD[_points.Length];
        for (var i = 0; i < scaled.Length; i++)
            scaled[i] = new PointD(bounds.X + (_points[i].X - old.X) * sx, bounds.Y + (_points[i].Y - old.Y) * sy);
        return this with { Points = scaled };
    }

    // Records compare arrays by reference; strokes are equal when their points are.
    public bool Equals(StrokeAnnotation? other) =>
        other is not null && base.Equals(other) && IsHighlighter == other.IsHighlighter && _points.AsSpan().SequenceEqual(other._points);

    public override int GetHashCode() => HashCode.Combine(base.GetHashCode(), IsHighlighter, _points.Length);

    private static RectD ComputeBounds(PointD[] points)
    {
        if (points.Length == 0) return RectD.Empty;
        double left = points[0].X, top = points[0].Y, right = left, bottom = top;
        for (var i = 1; i < points.Length; i++)
        {
            var p = points[i];
            if (p.X < left) left = p.X;
            else if (p.X > right) right = p.X;
            if (p.Y < top) top = p.Y;
            else if (p.Y > bottom) bottom = p.Y;
        }

        return new RectD(left, top, right - left, bottom - top);
    }
}

/// <summary>A straight line, optionally with arrowheads.</summary>
public sealed record LineAnnotation : Annotation
{
    public PointD Start { get; init; }
    public PointD End { get; init; }
    public bool IsArrow { get; init; }
    public ArrowheadStyle Arrowhead { get; init; } = ArrowheadStyle.Filled;

    public override AnnotationKind Kind => IsArrow ? AnnotationKind.Arrow : AnnotationKind.Line;
    public override RectD Bounds => RectD.FromPoints(Start, End);
    public override bool HasBoxHandles => false;

    public override Annotation Move(double dx, double dy) =>
        this with { Start = new PointD(Start.X + dx, Start.Y + dy), End = new PointD(End.X + dx, End.Y + dy) };

    public override Annotation WithBounds(RectD bounds)
    {
        var old = Bounds;
        var sx = old.Width > 0 ? bounds.Width / old.Width : 1;
        var sy = old.Height > 0 ? bounds.Height / old.Height : 1;
        PointD Map(PointD p) => new(bounds.X + (p.X - old.X) * sx, bounds.Y + (p.Y - old.Y) * sy);
        return this with { Start = Map(Start), End = Map(End) };
    }
}

/// <summary>A rectangle or an ellipse. A filled, fully opaque rectangle is the solid redaction tool.</summary>
public sealed record ShapeAnnotation : Annotation
{
    public RectD Rect { get; init; }
    public bool IsEllipse { get; init; }
    public double CornerRadius { get; init; }

    public bool IsFilled => FillColor is not null;
    public override AnnotationKind Kind => IsEllipse ? AnnotationKind.Ellipse : AnnotationKind.Rectangle;
    public override RectD Bounds => Rect;
    public override bool SupportsRotation => true;
    public override Annotation Move(double dx, double dy) => this with { Rect = Rect.Offset(dx, dy) };
    public override Annotation WithBounds(RectD bounds) => this with { Rect = bounds };
}

/// <summary>
/// Text placed on the screenshot. <see cref="Size"/> is the measured size of the laid out text; it is refreshed
/// through <see cref="ITextMeasurer"/> whenever the text or its font changes.
/// </summary>
public sealed record TextAnnotation : Annotation
{
    /// <summary>Stands for the interface font of the system, whatever that is on the machine.</summary>
    public const string DefaultFontFamily = "Default";

    public PointD Position { get; init; }
    public string Text { get; init; } = "";
    public string FontFamily { get; init; } = DefaultFontFamily;
    public double FontSize { get; init; } = 18;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public TextAlignmentMode Alignment { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }

    public override AnnotationKind Kind => AnnotationKind.Text;
    public override RectD Bounds => new(Position.X, Position.Y, Width, Height);
    public override bool SupportsRotation => true;
    public override Annotation Move(double dx, double dy) => this with { Position = new PointD(Position.X + dx, Position.Y + dy) };

    /// <summary>Resizing text scales its font; the measured size follows from the next measurement.</summary>
    public override Annotation WithBounds(RectD bounds)
    {
        var scale = Height > 0 ? bounds.Height / Height : 1;
        return this with
        {
            Position = bounds.TopLeft,
            FontSize = Math.Clamp(FontSize * scale, 6, 400),
            Width = bounds.Width,
            Height = bounds.Height,
        };
    }
}

/// <summary>A numbered marker. <see cref="Annotation.FillColor"/> is its background, <see cref="Annotation.StrokeColor"/> the number.</summary>
public sealed record StepAnnotation : Annotation
{
    public PointD Center { get; init; }
    public int Number { get; init; } = 1;
    public double Size { get; init; } = 28;
    public StepShape Shape { get; init; }

    public override AnnotationKind Kind => AnnotationKind.Step;
    public override RectD Bounds => RectD.FromCenter(Center, Size, Size);
    public override Annotation Move(double dx, double dy) => this with { Center = new PointD(Center.X + dx, Center.Y + dy) };

    public override Annotation WithBounds(RectD bounds) =>
        this with { Center = bounds.Center, Size = Math.Clamp(Math.Max(bounds.Width, bounds.Height), 12, 200) };
}

/// <summary>
/// Blur, pixelation or colour inversion of the screenshot inside a rectangle. The effect is computed from the
/// untouched screenshot whenever it is drawn, so it stays editable until the image is exported.
/// </summary>
public sealed record EffectAnnotation : Annotation
{
    public AnnotationKind Effect { get; init; } = AnnotationKind.Blur;
    public RectD Rect { get; init; }
    /// <summary>Blur radius or pixel block size in frame pixels; unused for inversion.</summary>
    public double Intensity { get; init; } = 12;

    public override AnnotationKind Kind => Effect;
    public override RectD Bounds => Rect;
    public override Annotation Move(double dx, double dy) => this with { Rect = Rect.Offset(dx, dy) };
    public override Annotation WithBounds(RectD bounds) => this with { Rect = bounds };
}

/// <summary>Measures laid out text. Implemented by the renderer so that measuring and drawing always agree.</summary>
public interface ITextMeasurer
{
    (double Width, double Height) Measure(TextAnnotation text);
}

/// <summary>
/// Estimates text size from the font size alone. Used where no renderer is available; the real measurer
/// replaces the estimate as soon as the text is drawn by the editor.
/// </summary>
public sealed class ApproximateTextMeasurer : ITextMeasurer
{
    public (double Width, double Height) Measure(TextAnnotation text)
    {
        var lines = text.Text.Split('\n');
        var longest = lines.Max(l => l.Length);
        return (Math.Ceiling(Math.Max(longest, 1) * text.FontSize * 0.55 + 8), Math.Ceiling(lines.Length * text.FontSize * 1.25 + 4));
    }
}
