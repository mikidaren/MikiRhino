namespace MikiRhino.OpenBim.Models;

public interface IElement { string Id { get; } }
public readonly record struct Point2(double X, double Y)
{
    public static Point2 operator +(Point2 a, Point2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Point2 operator -(Point2 a, Point2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Point2 operator *(Point2 a, double b) => new(a.X * b, a.Y * b);
    public double Distance(Point2 p) => Math.Sqrt((X - p.X) * (X - p.X) + (Y - p.Y) * (Y - p.Y));
}
public sealed record Level(string Id, string Name, double ElevationM, Point2[] Envelope) : IElement;
public sealed record Grid(string Id, Point2 Start, Point2 End) : IElement;
public sealed record ComponentType(string Id, string Name, double WidthM, double DepthM, double HeightM) : IElement;
public sealed record ComponentInstance(string Id, string LevelId, string TypeId, Point2 Position, double RotationDegrees = 0) : IElement;
public sealed record WallSegment(string Id, string LevelId, Point2 Start, Point2 End, double ThicknessM, double HeightM, string? TypeId = null) : IElement;
public sealed record SlabElement(string Id, string LevelId, Point2[] Vertices, double ThicknessM, string? TypeId = null) : IElement;
public sealed record Opening(string Id, string HostWallId, string Kind, double OffsetM, double ClearWidthM, double ClearHeightM, double SillHeightM = 0, string? TypeId = null) : IElement;
public sealed record StairLink(string Id, string FromLevelId, string ToLevelId, string[] LandingSpaceIds, double WidthM, string? TypeId = null) : IElement;
