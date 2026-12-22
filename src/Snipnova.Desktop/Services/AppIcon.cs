using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Snipnova.Desktop.Services;

/// <summary>The Snipnova mark: drawn from vector primitives inside the application, an icon file for the system.</summary>
public static class AppIcon
{
    private static readonly Uri IconUri = new("avares://Snipnova/Assets/Snipnova.ico");

    private static Bitmap? _bitmap;
    private static WindowIcon? _windowIcon;

    public static Bitmap Bitmap => _bitmap ??= Render(64);

    /// <summary>
    /// The icon of the windows, the taskbar and the tray. It is an .ico and not the drawing below: Windows picks
    /// the size it needs from it and gets a real icon handle, where Avalonia turns any other image into a cursor
    /// handle of a single size. Reading it is also cheaper than drawing and encoding a PNG at every start.
    /// </summary>
    public static WindowIcon WindowIcon
    {
        get
        {
            if (_windowIcon is not null) return _windowIcon;
            using var stream = AssetLoader.Open(IconUri);
            return _windowIcon = new WindowIcon(stream);
        }
    }

    private static Bitmap Render(int size)
    {
        var target = new RenderTargetBitmap(new PixelSize(size, size));
        using var context = target.CreateDrawingContext();
        var s = size / 24.0;
        using (context.PushTransform(Matrix.CreateScale(s, s)))
        {
            var background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#8E6BFF"), 0), new GradientStop(Color.Parse("#5B3DF5"), 1) },
            };
            context.DrawRectangle(background, null, new Rect(1, 1, 22, 22), 6, 6);

            var pen = new Pen(Brushes.White, 1.9, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var brackets = StreamGeometry.Parse("M6.5,10 V8 a1.5,1.5 0 0 1 1.5,-1.5 h2 M14,6.5 h2 a1.5,1.5 0 0 1 1.5,1.5 v2 M17.5,14 v2 a1.5,1.5 0 0 1 -1.5,1.5 h-2 M10,17.5 H8 a1.5,1.5 0 0 1 -1.5,-1.5 v-2");
            context.DrawGeometry(null, pen, brackets);
            context.DrawEllipse(Brushes.White, null, new Point(12, 12), 1.7, 1.7);
        }

        return target;
    }
}
