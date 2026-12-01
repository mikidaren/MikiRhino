namespace MikiRhino.OpenBim.Models;
public sealed record AreaProgram(double Min, double Target, double Max);
public sealed record SpacePolygon(string Id, string LevelId, string Name, Point2[] Vertices, AreaProgram? TargetAreaM2 = null, bool IsEntry = false) : IElement;
