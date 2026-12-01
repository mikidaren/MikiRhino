namespace MikiRhino.Tools.Site.Models;

/// <summary>Coverage is clipped footprint union; estimated FAR sums clipped floor areas, using height / 3.2 when levels are absent.</summary>
public sealed record SiteUrbanMetricsReport(int BuildingCount, double SiteAreaM2, double SiteCoverageRatio,
    double EstimatedContextFar, double HeightMinM, double HeightMedianM, double HeightP90M, double HeightMaxM,
    IReadOnlyList<SitePoint2D>? BuildableEnvelopePolygonM, double BuildableAreaM2);
