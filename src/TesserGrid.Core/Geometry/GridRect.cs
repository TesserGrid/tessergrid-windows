namespace TesserGrid.Core.Geometry;

public readonly record struct GridPoint(double X, double Y);

/// <summary>
/// Platform-independent rectangle in top-left global desktop coordinates (matching Win32 virtual screen coordinates).
/// </summary>
public readonly record struct GridRect(double X, double Y, double Width, double Height)
{
    public double MinX => X;
    public double MinY => Y;
    public double MaxX => X + Width;
    public double MaxY => Y + Height;
    public double MidX => X + Width / 2.0;
    public double MidY => Y + Height / 2.0;
    public double Area => Math.Max(0, Width) * Math.Max(0, Height);

    public GridRect Standardized()
    {
        var x = Width < 0 ? X + Width : X;
        var y = Height < 0 ? Y + Height : Y;
        return new GridRect(x, y, Math.Abs(Width), Math.Abs(Height));
    }

    public bool Contains(GridPoint point)
    {
        var s = Standardized();
        return point.X >= s.MinX && point.X <= s.MaxX && point.Y >= s.MinY && point.Y <= s.MaxY;
    }

    public GridRect? Intersect(GridRect other)
    {
        var a = Standardized();
        var b = other.Standardized();
        var x1 = Math.Max(a.MinX, b.MinX);
        var y1 = Math.Max(a.MinY, b.MinY);
        var x2 = Math.Min(a.MaxX, b.MaxX);
        var y2 = Math.Min(a.MaxY, b.MaxY);
        if (x2 <= x1 || y2 <= y1) return null;
        return new GridRect(x1, y1, x2 - x1, y2 - y1);
    }

    public GridRect Union(GridRect other)
    {
        var a = Standardized();
        var b = other.Standardized();
        var x1 = Math.Min(a.MinX, b.MinX);
        var y1 = Math.Min(a.MinY, b.MinY);
        var x2 = Math.Max(a.MaxX, b.MaxX);
        var y2 = Math.Max(a.MaxY, b.MaxY);
        return new GridRect(x1, y1, x2 - x1, y2 - y1);
    }

    public GridRect InsetBy(double dx, double dy)
    {
        var s = Standardized();
        return new GridRect(
            s.X + dx,
            s.Y + dy,
            Math.Max(0, s.Width - 2.0 * dx),
            Math.Max(0, s.Height - 2.0 * dy));
    }

    public static bool FramesAlign(GridRect a, GridRect b, double tolerance = 16.0)
    {
        var sa = a.Standardized();
        var sb = b.Standardized();
        return Math.Abs(sa.MinX - sb.MinX) <= tolerance &&
               Math.Abs(sa.MinY - sb.MinY) <= tolerance &&
               Math.Abs(sa.Width - sb.Width) <= tolerance &&
               Math.Abs(sa.Height - sb.Height) <= tolerance;
    }
}
