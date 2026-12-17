using System.Runtime.InteropServices;
using Snipnova.Core.Settings;

namespace Snipnova.Core.Editing;

public enum EditorTool
{
    Select,
    MoveRegion,
    Pencil,
    Line,
    Arrow,
    Rectangle,
    FilledRectangle,
    Ellipse,
    FilledEllipse,
    Highlighter,
    Text,
    StepCounter,
    Blur,
    Pixelate,
    Invert,
    Eyedropper,
}

public enum ToolGroup
{
    Selection,
    Drawing,
    Shapes,
    Annotation,
    Privacy,
    Properties,
}

[Flags]
public enum ToolPropertyFlags
{
    None = 0,
    Color = 1,
    SecondaryColor = 2,
    Thickness = 4,
    Opacity = 8,
    Font = 16,
    CornerRadius = 32,
    Arrowhead = 64,
    BlurIntensity = 128,
    PixelSize = 256,
    StepSize = 512,
    StepStart = 1024,
}

public static class ToolLimits
{
    public const double MinThickness = 1, MaxThickness = 64;
    public const double MinFontSize = 6, MaxFontSize = 200;
    public const double MinEffect = 2, MaxEffect = 64;
    public const double MinStepSize = 12, MaxStepSize = 120;
    public const double MaxCornerRadius = 100;
}

public static class EditorToolInfo
{
    /// <summary>Every tool in its default toolbar order.</summary>
    public static readonly EditorTool[] All = Enum.GetValues<EditorTool>();

    public static string Label(EditorTool tool) => tool switch
    {
        EditorTool.Select => "Select",
        EditorTool.MoveRegion => "Move capture region",
        EditorTool.Pencil => "Pencil",
        EditorTool.Line => "Line",
        EditorTool.Arrow => "Arrow",
        EditorTool.Rectangle => "Rectangle",
        EditorTool.FilledRectangle => "Filled rectangle / solid redaction",
        EditorTool.Ellipse => "Ellipse",
        EditorTool.FilledEllipse => "Filled ellipse",
        EditorTool.Highlighter => "Highlighter",
        EditorTool.Text => "Text",
        EditorTool.StepCounter => "Step counter",
        EditorTool.Blur => "Blur",
        EditorTool.Pixelate => "Pixelate",
        EditorTool.Invert => "Invert colors",
        EditorTool.Eyedropper => "Eyedropper",
        _ => tool.ToString(),
    };

    public static ToolGroup Group(EditorTool tool) => tool switch
    {
        EditorTool.Select or EditorTool.MoveRegion => ToolGroup.Selection,
        EditorTool.Pencil or EditorTool.Line or EditorTool.Arrow or EditorTool.Highlighter => ToolGroup.Drawing,
        EditorTool.Rectangle or EditorTool.FilledRectangle or EditorTool.Ellipse or EditorTool.FilledEllipse => ToolGroup.Shapes,
        EditorTool.Text or EditorTool.StepCounter => ToolGroup.Annotation,
        EditorTool.Blur or EditorTool.Pixelate or EditorTool.Invert => ToolGroup.Privacy,
        _ => ToolGroup.Properties,
    };

    /// <summary>The id of the shortcut that activates the tool.</summary>
    public static string ShortcutId(EditorTool tool) => "tool." + tool;

    public static ToolPropertyFlags Properties(EditorTool tool) => tool switch
    {
        EditorTool.Pencil or EditorTool.Line => ToolPropertyFlags.Color | ToolPropertyFlags.Thickness | ToolPropertyFlags.Opacity,
        EditorTool.Highlighter => ToolPropertyFlags.Color | ToolPropertyFlags.Thickness | ToolPropertyFlags.Opacity,
        EditorTool.Arrow => ToolPropertyFlags.Color | ToolPropertyFlags.Thickness | ToolPropertyFlags.Opacity | ToolPropertyFlags.Arrowhead,
        EditorTool.Rectangle =>
            ToolPropertyFlags.Color | ToolPropertyFlags.SecondaryColor | ToolPropertyFlags.Thickness | ToolPropertyFlags.Opacity | ToolPropertyFlags.CornerRadius,
        EditorTool.FilledRectangle => ToolPropertyFlags.Color | ToolPropertyFlags.Opacity | ToolPropertyFlags.CornerRadius,
        EditorTool.Ellipse => ToolPropertyFlags.Color | ToolPropertyFlags.SecondaryColor | ToolPropertyFlags.Thickness | ToolPropertyFlags.Opacity,
        EditorTool.FilledEllipse => ToolPropertyFlags.Color | ToolPropertyFlags.Opacity,
        EditorTool.Text => ToolPropertyFlags.Color | ToolPropertyFlags.SecondaryColor | ToolPropertyFlags.Opacity | ToolPropertyFlags.Font,
        EditorTool.StepCounter =>
            ToolPropertyFlags.Color | ToolPropertyFlags.SecondaryColor | ToolPropertyFlags.Opacity | ToolPropertyFlags.StepSize | ToolPropertyFlags.StepStart,
        EditorTool.Blur => ToolPropertyFlags.BlurIntensity,
        EditorTool.Pixelate => ToolPropertyFlags.PixelSize,
        _ => ToolPropertyFlags.None,
    };

    /// <summary>What the second colour of a tool means, for the label next to it.</summary>
    public static string SecondaryColorLabel(EditorTool tool) => tool switch
    {
        EditorTool.Text => "Background",
        EditorTool.StepCounter => "Number",
        _ => "Fill",
    };

    /// <summary>The tool that creates annotations like the given one; its property set applies to the annotation.</summary>
    public static EditorTool ToolFor(Annotation annotation) => annotation switch
    {
        StrokeAnnotation { IsHighlighter: true } => EditorTool.Highlighter,
        StrokeAnnotation => EditorTool.Pencil,
        LineAnnotation { IsArrow: true } => EditorTool.Arrow,
        LineAnnotation => EditorTool.Line,
        ShapeAnnotation { IsEllipse: true, StrokeThickness: <= 0 } => EditorTool.FilledEllipse,
        ShapeAnnotation { IsEllipse: true } => EditorTool.Ellipse,
        ShapeAnnotation { StrokeThickness: <= 0 } => EditorTool.FilledRectangle,
        ShapeAnnotation => EditorTool.Rectangle,
        TextAnnotation => EditorTool.Text,
        StepAnnotation => EditorTool.StepCounter,
        EffectAnnotation { Effect: AnnotationKind.Pixelate } => EditorTool.Pixelate,
        EffectAnnotation { Effect: AnnotationKind.Invert } => EditorTool.Invert,
        EffectAnnotation => EditorTool.Blur,
        _ => EditorTool.Select,
    };
}

/// <summary>
/// The adjustable properties of a drawing tool. <see cref="Color"/> is the main colour (stroke, or the fill of a
/// filled shape and a step marker). <see cref="SecondaryColor"/> is the optional fill of an outlined shape, the
/// background of text and the number colour of a step marker.
/// </summary>
public sealed record ToolProperties
{
    public Rgba Color { get; init; } = new(0xE5, 0x48, 0x4D);
    public Rgba? SecondaryColor { get; init; }
    public double Thickness { get; init; } = 3;
    public double Opacity { get; init; } = 1;
    public string FontFamily { get; init; } = TextAnnotation.DefaultFontFamily;
    public double FontSize { get; init; } = 18;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public TextAlignmentMode Alignment { get; init; }
    public double CornerRadius { get; init; }
    public ArrowheadStyle Arrowhead { get; init; }
    public double BlurIntensity { get; init; } = 12;
    public double PixelSize { get; init; } = 12;
    public double StepSize { get; init; } = 28;
    public StepShape StepShape { get; init; }

    public ToolProperties Normalized() => this with
    {
        Thickness = Math.Clamp(Thickness, ToolLimits.MinThickness, ToolLimits.MaxThickness),
        Opacity = Math.Clamp(Opacity, 0.05, 1),
        FontSize = Math.Clamp(FontSize, ToolLimits.MinFontSize, ToolLimits.MaxFontSize),
        CornerRadius = Math.Clamp(CornerRadius, 0, ToolLimits.MaxCornerRadius),
        BlurIntensity = Math.Clamp(BlurIntensity, ToolLimits.MinEffect, ToolLimits.MaxEffect),
        PixelSize = Math.Clamp(PixelSize, ToolLimits.MinEffect, ToolLimits.MaxEffect),
        StepSize = Math.Clamp(StepSize, ToolLimits.MinStepSize, ToolLimits.MaxStepSize),
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? TextAnnotation.DefaultFontFamily : FontFamily,
    };

    public static ToolProperties FromStored(StoredToolProperties s) => new ToolProperties
    {
        Color = Rgba.Parse(s.Color, new Rgba(0xE5, 0x48, 0x4D)),
        SecondaryColor = Rgba.TryParse(s.SecondaryColor, out var secondary) ? secondary : null,
        Thickness = s.Thickness,
        Opacity = s.Opacity,
        FontFamily = s.FontFamily,
        FontSize = s.FontSize,
        Bold = s.Bold,
        Italic = s.Italic,
        Underline = s.Underline,
        Alignment = Enum.IsDefined(s.Alignment) ? s.Alignment : TextAlignmentMode.Left,
        CornerRadius = s.CornerRadius,
        Arrowhead = Enum.IsDefined(s.Arrowhead) ? s.Arrowhead : ArrowheadStyle.Filled,
        BlurIntensity = s.BlurIntensity,
        PixelSize = s.PixelSize,
        StepSize = s.StepSize,
        StepShape = Enum.IsDefined(s.StepShape) ? s.StepShape : StepShape.Circle,
    }.Normalized();

    public StoredToolProperties ToStored() => new()
    {
        Color = Color.ToHex(),
        SecondaryColor = SecondaryColor?.ToHex(),
        Thickness = Thickness,
        Opacity = Opacity,
        FontFamily = FontFamily,
        FontSize = FontSize,
        Bold = Bold,
        Italic = Italic,
        Underline = Underline,
        Alignment = Alignment,
        CornerRadius = CornerRadius,
        Arrowhead = Arrowhead,
        BlurIntensity = BlurIntensity,
        PixelSize = PixelSize,
        StepSize = StepSize,
        StepShape = StepShape,
    };
}

/// <summary>Translates between tool properties and the properties of annotations.</summary>
public static class ToolPropertyMapper
{
    /// <summary>Reads the properties of an existing annotation, so the properties panel can show and edit them.</summary>
    public static ToolProperties FromAnnotation(Annotation annotation, ToolProperties fallback) => annotation switch
    {
        ShapeAnnotation { StrokeThickness: <= 0 } s => fallback with
        {
            Color = s.FillColor ?? s.StrokeColor, SecondaryColor = null, Opacity = s.Opacity, CornerRadius = s.CornerRadius,
        },
        ShapeAnnotation s => fallback with
        {
            Color = s.StrokeColor, SecondaryColor = s.FillColor, Thickness = s.StrokeThickness, Opacity = s.Opacity, CornerRadius = s.CornerRadius,
        },
        LineAnnotation l => fallback with { Color = l.StrokeColor, Thickness = l.StrokeThickness, Opacity = l.Opacity, Arrowhead = l.Arrowhead },
        StrokeAnnotation s => fallback with { Color = s.StrokeColor, Thickness = s.StrokeThickness, Opacity = s.Opacity },
        TextAnnotation t => fallback with
        {
            Color = t.StrokeColor, SecondaryColor = t.FillColor, Opacity = t.Opacity, FontFamily = t.FontFamily, FontSize = t.FontSize,
            Bold = t.Bold, Italic = t.Italic, Underline = t.Underline, Alignment = t.Alignment,
        },
        StepAnnotation s => fallback with
        {
            Color = s.FillColor ?? fallback.Color, SecondaryColor = s.StrokeColor, Opacity = s.Opacity, StepSize = s.Size, StepShape = s.Shape,
        },
        EffectAnnotation { Effect: AnnotationKind.Pixelate } e => fallback with { PixelSize = e.Intensity },
        EffectAnnotation e => fallback with { BlurIntensity = e.Intensity },
        _ => fallback,
    };

    /// <summary>Returns the annotation with the given properties applied. Properties the annotation does not have are ignored.</summary>
    public static Annotation Apply(Annotation annotation, ToolProperties p) => annotation switch
    {
        ShapeAnnotation { StrokeThickness: <= 0 } s => s with { FillColor = p.Color, StrokeColor = p.Color, Opacity = p.Opacity, CornerRadius = p.CornerRadius },
        ShapeAnnotation s => s with
        {
            StrokeColor = p.Color, FillColor = p.SecondaryColor, StrokeThickness = p.Thickness, Opacity = p.Opacity, CornerRadius = p.CornerRadius,
        },
        LineAnnotation l => l with { StrokeColor = p.Color, StrokeThickness = p.Thickness, Opacity = p.Opacity, Arrowhead = p.Arrowhead },
        StrokeAnnotation s => s with { StrokeColor = p.Color, StrokeThickness = p.Thickness, Opacity = p.Opacity },
        TextAnnotation t => t with
        {
            StrokeColor = p.Color, FillColor = p.SecondaryColor, Opacity = p.Opacity, FontFamily = p.FontFamily, FontSize = p.FontSize,
            Bold = p.Bold, Italic = p.Italic, Underline = p.Underline, Alignment = p.Alignment,
        },
        StepAnnotation s => s with
        {
            FillColor = p.Color, StrokeColor = p.SecondaryColor ?? Rgba.White, Opacity = p.Opacity, Size = p.StepSize, Shape = p.StepShape,
        },
        EffectAnnotation { Effect: AnnotationKind.Pixelate } e => e with { Intensity = p.PixelSize },
        EffectAnnotation { Effect: AnnotationKind.Blur } e => e with { Intensity = p.BlurIntensity },
        _ => annotation,
    };
}

/// <summary>
/// Keeps the last used properties of every tool independently and persists them in the settings when the user
/// wants them remembered.
/// </summary>
public sealed class ToolPropertiesService
{
    private readonly EditorSettings _settings;
    private readonly Dictionary<EditorTool, ToolProperties> _properties = [];

    public ToolPropertiesService(EditorSettings settings)
    {
        _settings = settings;
        if (!settings.RememberToolProperties) return;
        foreach (var (name, stored) in settings.ToolProperties)
            if (Enum.TryParse<EditorTool>(name, out var tool)) _properties[tool] = ToolProperties.FromStored(stored);
    }

    public ToolProperties Get(EditorTool tool) => _properties.TryGetValue(tool, out var p) ? p : _properties[tool] = Defaults(tool);

    /// <summary>Stores the properties for the tool. Returns true when the settings changed and should be saved.</summary>
    public bool Set(EditorTool tool, ToolProperties properties)
    {
        properties = properties.Normalized();
        if (_properties.TryGetValue(tool, out var current) && current == properties) return false;
        _properties[tool] = properties;
        if (!_settings.RememberToolProperties) return false;
        _settings.ToolProperties[tool.ToString()] = properties.ToStored();
        return true;
    }

    public ToolProperties Defaults(EditorTool tool)
    {
        var color = Rgba.Parse(_settings.DefaultAnnotationColor, new Rgba(0xE5, 0x48, 0x4D));
        var p = new ToolProperties
        {
            Color = color,
            Thickness = _settings.DefaultStrokeThickness,
            FontSize = _settings.DefaultTextSize,
            BlurIntensity = _settings.DefaultBlurIntensity,
            PixelSize = _settings.DefaultPixelSize,
        };
        return (tool switch
        {
            EditorTool.Highlighter => p with { Color = new Rgba(0xFF, 0xD6, 0x0A), Thickness = 16, Opacity = _settings.DefaultHighlighterOpacity },
            // Solid redaction must hide what is underneath, so it starts black and fully opaque.
            EditorTool.FilledRectangle => p with { Color = Rgba.Black, Opacity = 1 },
            EditorTool.StepCounter => p with { SecondaryColor = Rgba.White },
            _ => p,
        }).Normalized();
    }
}

/// <summary>Creates annotations for the tools that are drawn by dragging, honouring the Shift and Alt modifiers.</summary>
public sealed class DrawingToolController
{
    private readonly List<PointD> _points = [];
    private EditorTool _tool;
    private ToolProperties _properties = new();
    private PointD _origin;
    private PointD _current;
    private bool _shift;
    private bool _alt;
    private Annotation? _preview;
    private bool _previewStale;
    private Guid _id;

    public bool IsDrawing { get; private set; }
    public EditorTool Tool => _tool;

    public static bool IsDragTool(EditorTool tool) =>
        tool is not (EditorTool.Select or EditorTool.MoveRegion or EditorTool.Text or EditorTool.StepCounter or EditorTool.Eyedropper);

    /// <summary>The annotation as it would be created right now; drawn as a preview while dragging.</summary>
    public Annotation? Preview
    {
        get
        {
            if (!IsDrawing) return null;
            if (_previewStale)
            {
                _preview = Build();
                _previewStale = false;
            }

            return _preview;
        }
    }

    public void Begin(EditorTool tool, PointD point, ToolProperties properties)
    {
        if (!IsDragTool(tool)) return;
        _tool = tool;
        _properties = properties;
        _origin = _current = point;
        _shift = _alt = false;
        _id = Guid.NewGuid();
        _points.Clear();
        _points.Add(point);
        IsDrawing = true;
        _previewStale = true;
    }

    public void Update(PointD point, bool shift, bool alt)
    {
        if (!IsDrawing) return;
        _shift = shift;
        _alt = alt;
        _current = point;
        // Points closer than a pixel add nothing to a freehand stroke but cost on every redraw.
        if (_tool is EditorTool.Pencil or EditorTool.Highlighter && _points[^1].DistanceTo(point) >= 1) _points.Add(point);
        _previewStale = true;
    }

    /// <summary>Finishes the operation. Returns null when nothing worth keeping was drawn, for example after a plain click.</summary>
    public Annotation? Complete()
    {
        if (!IsDrawing) return null;
        var result = Build();
        Cancel();
        if (result is StrokeAnnotation stroke) return stroke.Points.Length >= 2 ? stroke : null;
        if (result is LineAnnotation line) return line.Start.DistanceTo(line.End) >= 3 ? line : null;
        return result is not null && result.Bounds.Width >= 3 && result.Bounds.Height >= 3 ? result : null;
    }

    public void Cancel()
    {
        IsDrawing = false;
        _preview = null;
        _points.Clear();
    }

    /// <summary>Snaps <paramref name="end"/> to the nearest 45 degree direction as seen from <paramref name="start"/>.</summary>
    public static PointD SnapAngle(PointD start, PointD end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length == 0) return end;
        var step = Math.PI / 4;
        var angle = Math.Round(Math.Atan2(dy, dx) / step) * step;
        return new PointD(start.X + Math.Cos(angle) * length, start.Y + Math.Sin(angle) * length);
    }

    /// <summary>The rectangle spanned by a drag: Shift makes it square, Alt grows it from the centre.</summary>
    public static RectD DragRect(PointD origin, PointD current, bool square, bool fromCenter)
    {
        var dx = current.X - origin.X;
        var dy = current.Y - origin.Y;
        if (square)
        {
            var side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -side : side;
            dy = dy < 0 ? -side : side;
        }

        return fromCenter
            ? new RectD(origin.X - Math.Abs(dx), origin.Y - Math.Abs(dy), Math.Abs(dx) * 2, Math.Abs(dy) * 2)
            : RectD.FromPoints(origin, new PointD(origin.X + dx, origin.Y + dy));
    }

    private Annotation? Build()
    {
        var p = _properties;
        switch (_tool)
        {
            case EditorTool.Pencil or EditorTool.Highlighter:
                return new StrokeAnnotation
                {
                    Id = _id, IsHighlighter = _tool == EditorTool.Highlighter, Points = CollectionsMarshal.AsSpan(_points).ToArray(),
                    StrokeColor = p.Color, StrokeThickness = p.Thickness, Opacity = p.Opacity,
                };
            case EditorTool.Line or EditorTool.Arrow:
                var start = _origin;
                var end = _shift ? SnapAngle(_origin, _current) : _current;
                if (_alt) start = new PointD(_origin.X * 2 - end.X, _origin.Y * 2 - end.Y);
                return new LineAnnotation
                {
                    Id = _id, Start = start, End = end, IsArrow = _tool == EditorTool.Arrow, Arrowhead = p.Arrowhead,
                    StrokeColor = p.Color, StrokeThickness = p.Thickness, Opacity = p.Opacity,
                };
            case EditorTool.Rectangle or EditorTool.Ellipse:
                return new ShapeAnnotation
                {
                    Id = _id, Rect = DragRect(_origin, _current, _shift, _alt), IsEllipse = _tool == EditorTool.Ellipse,
                    StrokeColor = p.Color, FillColor = p.SecondaryColor, StrokeThickness = p.Thickness, Opacity = p.Opacity,
                    CornerRadius = _tool == EditorTool.Rectangle ? p.CornerRadius : 0,
                };
            case EditorTool.FilledRectangle or EditorTool.FilledEllipse:
                return new ShapeAnnotation
                {
                    Id = _id, Rect = DragRect(_origin, _current, _shift, _alt), IsEllipse = _tool == EditorTool.FilledEllipse,
                    StrokeColor = p.Color, FillColor = p.Color, StrokeThickness = 0, Opacity = p.Opacity,
                    CornerRadius = _tool == EditorTool.FilledRectangle ? p.CornerRadius : 0,
                };
            case EditorTool.Blur or EditorTool.Pixelate or EditorTool.Invert:
                return new EffectAnnotation
                {
                    Id = _id, Rect = DragRect(_origin, _current, _shift, _alt),
                    Effect = _tool switch { EditorTool.Pixelate => AnnotationKind.Pixelate, EditorTool.Invert => AnnotationKind.Invert, _ => AnnotationKind.Blur },
                    Intensity = _tool == EditorTool.Pixelate ? p.PixelSize : p.BlurIntensity,
                };
            default:
                return null;
        }
    }
}

/// <summary>Numbering of step markers.</summary>
public static class StepCounter
{
    /// <summary>
    /// Closes the gaps left by deleted markers: every remaining marker with a higher number moves down, and so
    /// does the number the next marker will get. Returns that next number.
    /// </summary>
    public static int Renumber(AnnotationCollection annotations, IReadOnlyCollection<int> deletedNumbers, int nextStep)
    {
        if (deletedNumbers.Count == 0) return nextStep;
        foreach (var annotation in annotations.Snapshot())
        {
            if (annotation is not StepAnnotation step) continue;
            var shift = deletedNumbers.Count(n => n < step.Number);
            if (shift > 0) annotations.Replace(step with { Number = step.Number - shift });
        }

        return nextStep - deletedNumbers.Count(n => n < nextStep);
    }
}
