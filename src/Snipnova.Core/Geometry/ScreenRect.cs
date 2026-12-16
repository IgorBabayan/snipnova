namespace Snipnova.Core.Geometry;

/// <summary>A point in physical pixels.</summary>
public readonly record struct ScreenPoint(int X, int Y);

/// <summary>An axis-aligned rectangle in physical pixels. <see cref="Right"/> and <see cref="Bottom"/> are exclusive.</summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public static readonly ScreenRect Empty = default;

    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => IsEmpty ? 0 : (long)Width * Height;

    public static ScreenRect FromEdges(int left, int top, int right, int bottom) =>
        new(Math.Min(left, right), Math.Min(top, bottom), Math.Abs(right - left), Math.Abs(bottom - top));

    public static ScreenRect FromPoints(ScreenPoint a, ScreenPoint b) => FromEdges(a.X, a.Y, b.X, b.Y);

    public bool Contains(ScreenPoint p) => p.X >= X && p.X < Right && p.Y >= Y && p.Y < Bottom;

    public bool Contains(ScreenRect other) =>
        !other.IsEmpty && other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    public bool IntersectsWith(ScreenRect other) => !Intersect(other).IsEmpty;

    public ScreenRect Intersect(ScreenRect other)
    {
        var left = Math.Max(X, other.X);
        var top = Math.Max(Y, other.Y);
        var right = Math.Min(Right, other.Right);
        var bottom = Math.Min(Bottom, other.Bottom);
        return right <= left || bottom <= top ? Empty : new ScreenRect(left, top, right - left, bottom - top);
    }

    public ScreenRect Union(ScreenRect other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        var left = Math.Min(X, other.X);
        var top = Math.Min(Y, other.Y);
        return new ScreenRect(left, top, Math.Max(Right, other.Right) - left, Math.Max(Bottom, other.Bottom) - top);
    }

    public ScreenRect Offset(int dx, int dy) => this with { X = X + dx, Y = Y + dy };

    /// <summary>Moves the rectangle so it lies inside <paramref name="bounds"/> without changing its size (when it fits).</summary>
    public ScreenRect MoveInside(ScreenRect bounds)
    {
        var x = Math.Max(bounds.X, Math.Min(X, bounds.Right - Width));
        var y = Math.Max(bounds.Y, Math.Min(Y, bounds.Bottom - Height));
        return this with { X = x, Y = y };
    }
}
