namespace MikiRhino.Tools.Site.Models;

/// <summary>Rings include their repeated closing vertex. Coordinates and heights are metres.</summary>
public sealed record SiteBuilding(string OsmId, IReadOnlyList<SitePoint2D> FootprintM, double HeightM,
    double? Levels = null, string? Name = null, string? Use = null, bool HeightWasFallback = false)
{
    public IReadOnlyList<IReadOnlyList<SitePoint2D>> HolesM { get; init; } = [];
}

public sealed record SiteRoad(IReadOnlyList<SitePoint2D> CenterlineM, string RoadClass, double WidthM, string? Name = null);
public sealed record SitePolygon(IReadOnlyList<SitePoint2D> OuterRingM)
{
    public IReadOnlyList<IReadOnlyList<SitePoint2D>> HolesM { get; init; } = [];
}

public sealed record SiteContextModel(SiteOrigin Origin, IReadOnlyList<SiteBuilding> Buildings,
    IReadOnlyList<SiteRoad> Roads, IReadOnlyList<SitePolygon> WaterPolygons, IReadOnlyList<SitePolygon> ParkPolygons)
{
    public int SkippedCount { get; init; }
    public IReadOnlyList<string> SkippedReasons { get; init; } = [];
    public double RadiusM => Origin.RadiusM;
    public int MissingHeightFallbackCount => Buildings.Count(building => building.HeightWasFallback);
}
