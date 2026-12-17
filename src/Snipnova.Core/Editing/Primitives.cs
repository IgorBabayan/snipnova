using System.Globalization;

namespace Snipnova.Core.Editing;

/// <summary>A point in frame pixels with sub-pixel precision.</summary>
public readonly record struct PointD(double X, double Y)
{
    public static PointD operator +(PointD a, PointD b) => new(a.X + b.X, a.Y + b.Y);
    public static PointD operator -(PointD a, PointD b) => new(a.X - b.X, a.Y - b.Y);

    public double DistanceTo(PointD other)
    {
        var dx = X - other.X;
        var dy = Y - other.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Rotates the point around <paramref name="center"/> by <paramref name="degrees"/> (clockwise on screen).</summary>
    public PointD RotateAround(PointD center, double degrees)
    {
        if (degrees == 0) return this;
        var radians = degrees * Math.PI / 180.0;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var dx = X - center.X;
        var dy = Y - center.Y;
        return new PointD(center.X + dx * cos - dy * sin, center.Y + dx * sin + dy * cos);
    }
}

/// <summary>An axis-aligned rectangle in frame pixels. Width and height are never negative.</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public static readonly RectD Empty = default;

    public double Right => X + Width;
    public double Bottom => Y + Height;
    public PointD Center => new(X + Width / 2, Y + Height / 2);
    public PointD TopLeft => new(X, Y);
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static RectD FromPoints(PointD a, PointD b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

    public static RectD FromCenter(PointD center, double width, double height) =>
        new(center.X - width / 2, center.Y - height / 2, width, height);

    public bool Contains(PointD p) => p.X >= X && p.X <= Right && p.Y >= Y && p.Y <= Bottom;

    public bool IntersectsWith(RectD other) => other.X <= Right && other.Right >= X && other.Y <= Bottom && other.Bottom >= Y;

    public RectD Union(RectD other)
    {
        var left = Math.Min(X, other.X);
        var top = Math.Min(Y, other.Y);
        return new RectD(left, top, Math.Max(Right, other.Right) - left, Math.Max(Bottom, other.Bottom) - top);
    }

    public RectD Inflate(double amount) => new(X - amount, Y - amount, Math.Max(0, Width + amount * 2), Math.Max(0, Height + amount * 2));

    public RectD Offset(double dx, double dy) => this with { X = X + dx, Y = Y + dy };

    /// <summary>The axis-aligned box around this rectangle after rotating it around its centre.</summary>
    public RectD RotatedBounds(double degrees)
    {
        if (degrees == 0) return this;
        var c = Center;
        var a = new PointD(X, Y).RotateAround(c, degrees);
        var b = new PointD(Right, Y).RotateAround(c, degrees);
        var d = new PointD(Right, Bottom).RotateAround(c, degrees);
        var e = new PointD(X, Bottom).RotateAround(c, degrees);
        var left = Math.Min(Math.Min(a.X, b.X), Math.Min(d.X, e.X));
        var top = Math.Min(Math.Min(a.Y, b.Y), Math.Min(d.Y, e.Y));
        var right = Math.Max(Math.Max(a.X, b.X), Math.Max(d.X, e.X));
        var bottom = Math.Max(Math.Max(a.Y, b.Y), Math.Max(d.Y, e.Y));
        return new RectD(left, top, right - left, bottom - top);
    }
}

/// <summary>A straight (not premultiplied) 32-bit colour.</summary>
public readonly record struct Rgba(byte R, byte G, byte B, byte A = 255)
{
    public static readonly Rgba Black = new(0, 0, 0);
    public static readonly Rgba White = new(255, 255, 255);
    public static readonly Rgba Transparent = new(0, 0, 0, 0);

    public Rgba WithAlpha(byte alpha) => this with { A = alpha };

    /// <summary>"#RRGGBB" for opaque colours, "#RRGGBBAA" otherwise.</summary>
    public string ToHex() => A == 255
        ? string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}")
        : string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}{A:X2}");

    /// <summary>Accepts "RGB", "RRGGBB" and "RRGGBBAA", with or without a leading '#'.</summary>
    public static bool TryParse(string? text, out Rgba color)
    {
        color = Black;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.AsSpan().Trim();
        if (s[0] == '#') s = s[1..];
        foreach (var ch in s)
            if (!char.IsAsciiHexDigit(ch)) return false;

        switch (s.Length)
        {
            case 3:
                color = new Rgba(Nibble(s[0]), Nibble(s[1]), Nibble(s[2]));
                return true;
            case 6:
                color = new Rgba(Byte(s, 0), Byte(s, 2), Byte(s, 4));
                return true;
            case 8:
                color = new Rgba(Byte(s, 0), Byte(s, 2), Byte(s, 4), Byte(s, 6));
                return true;
            default:
                return false;
        }

        static byte Nibble(char c) => (byte)(Convert.ToInt32(c.ToString(), 16) * 17);
        static byte Byte(ReadOnlySpan<char> s, int at) => byte.Parse(s.Slice(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    public static Rgba Parse(string text, Rgba fallback) => TryParse(text, out var c) ? c : fallback;
}
