namespace MikiRhino.Tools.Drawing.Models;

/// <summary>All paper rectangles use millimetres and a lower-left origin.</summary>
public readonly record struct PaperRectangle(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Top => Y + Height;
    public bool Overlaps(PaperRectangle other) => X < other.Right && Right > other.X && Y < other.Top && Top > other.Y;
    public bool Contains(PaperRectangle other) => other.X >= X && other.Y >= Y && other.Right <= Right && other.Top <= Top;
}

public sealed record DrawingViewExtent(string ViewName, double Width, double Height);
public sealed record DetailPlacement(string ViewName, PaperRectangle Bounds, PaperRectangle DrawingBounds, DrawingScale Scale);
public sealed record SheetCompositionPlan(PaperFormat Format, PaperOrientation Orientation, PaperSize PageSize,
    double MarginMillimeters, PaperRectangle Titleblock, IReadOnlyList<DetailPlacement> Details);
