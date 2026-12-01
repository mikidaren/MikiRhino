using MikiRhino.Tools.Site.Engines;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Tests;

public sealed class SiteUrbanMetricsEngineTests
{
    [Fact]
    public void ComputesExactCoverageFarAndInterpolatedHeightQuantiles()
    {
        var buildings = Enumerable.Range(1, 4).Select(i => new SiteBuilding(i.ToString(), Box(i * 15, 0, 10, 10), i * 10, i)).ToArray();
        var report = SiteUrbanMetricsEngine.Analyze(buildings, Box(0, 0, 100, 100));
        Assert.Equal(4, report.BuildingCount);
        Assert.Equal(10000, report.SiteAreaM2);
        Assert.Equal(.04, report.SiteCoverageRatio, 12);
        Assert.Equal(.1, report.EstimatedContextFar, 12);
        Assert.Equal(10, report.HeightMinM);
        Assert.Equal(25, report.HeightMedianM);
        Assert.Equal(37, report.HeightP90M, 12);
        Assert.Equal(40, report.HeightMaxM);
    }

    [Fact]
    public void ClipsCrossingFootprintsAndDoesNotDoubleCountOverlapOrOutsideBuildings()
    {
        SiteBuilding[] buildings = [new("a", Box(-5, 0, 10, 10), 9.6), new("b", Box(0, 0, 10, 10), 16, 5), new("outside", Box(30, 30, 10, 10), 100)];
        var report = SiteUrbanMetricsEngine.Analyze(buildings, Box(0, 0, 20, 20));
        Assert.Equal(2, report.BuildingCount);
        Assert.Equal(.25, report.SiteCoverageRatio, 12); // Union is 100 m2, not 150 m2.
        Assert.Equal((50 * 3 + 100 * 5) / 400d, report.EstimatedContextFar, 12);
        Assert.Equal(16, report.HeightMaxM);
    }

    [Fact]
    public void SubtractsCourtyardHolesBeforeCoverageAndFloorArea()
    {
        var building = new SiteBuilding("courtyard", Box(0, 0, 20, 20), 9.6, 3) { HolesM = [Box(5, 5, 10, 10)] };
        var report = SiteUrbanMetricsEngine.Analyze([building], Box(0, 0, 20, 20));
        Assert.Equal(.75, report.SiteCoverageRatio, 12);
        Assert.Equal(2.25, report.EstimatedContextFar, 12);
        // A separate building inside the courtyard contributes only its own footprint.
        var filled = SiteUrbanMetricsEngine.Analyze([building, new("infill", Box(5, 5, 10, 10), 3.2, 1)], Box(0, 0, 20, 20));
        Assert.Equal(1, filled.SiteCoverageRatio, 12);
    }

    [Fact]
    public void ClipsConcaveSiteExactlyWithoutRequiringConvexityForMetricsOnly()
    {
        SitePoint2D[] lShape = [new(0, 0), new(20, 0), new(20, 10), new(10, 10), new(10, 20), new(0, 20), new(0, 0)];
        var report = SiteUrbanMetricsEngine.Analyze([new("a", Box(5, 5, 10, 10), 3.2, 1)], lShape);
        Assert.Equal(300, report.SiteAreaM2);
        Assert.Equal(.25, report.SiteCoverageRatio, 12);
        Assert.Throws<InvalidOperationException>(() => SiteUrbanMetricsEngine.Analyze([], lShape, 1, 1, 1));
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void UsesSouthFrontNorthRearAndEastWestSidesIndependentOfWinding(bool reverse)
    {
        var boundary = Box(0, 0, 100, 80);
        if (reverse) Array.Reverse(boundary);
        var report = SiteUrbanMetricsEngine.Analyze([], boundary, 10, 5, 20);
        var envelope = Assert.IsAssignableFrom<IReadOnlyList<SitePoint2D>>(report.BuildableEnvelopePolygonM);
        Assert.Equal(4500, report.BuildableAreaM2, 9);
        Assert.Equal(5, envelope.Min(point => point.X), 9);
        Assert.Equal(95, envelope.Max(point => point.X), 9);
        Assert.Equal(10, envelope.Min(point => point.Y), 9);
        Assert.Equal(60, envelope.Max(point => point.Y), 9);
        Assert.Equal(envelope[0], envelope[^1]);
    }

    [Fact]
    public void ConvexTriangleOffsetUsesDominantNormalsAndCollapseIsEmpty()
    {
        SitePoint2D[] triangle = [new(0, 0), new(100, 0), new(50, 100), new(0, 0)];
        var report = SiteUrbanMetricsEngine.Analyze([], triangle, 10, 0, 0);
        Assert.Equal(4050, report.BuildableAreaM2, 8);
        var collapsed = SiteUrbanMetricsEngine.Analyze([], Box(0, 0, 10, 10), 10, 1, 10);
        Assert.Empty(collapsed.BuildableEnvelopePolygonM!);
        Assert.Equal(0, collapsed.BuildableAreaM2);
        Assert.Equal(0, collapsed.HeightMedianM);
        Assert.Equal(0, collapsed.EstimatedContextFar);
    }

    [Fact]
    public void RejectsInvalidPolygonsHolesHeightsAndSetbacks()
    {
        var boundary = Box(0, 0, 100, 100);
        Assert.Throws<InvalidOperationException>(() => SiteUrbanMetricsEngine.Analyze([], boundary, double.NaN));
        Assert.Throws<InvalidOperationException>(() => SiteUrbanMetricsEngine.Analyze([], boundary, -1));
        Assert.Throws<InvalidOperationException>(() => SiteUrbanMetricsEngine.Analyze([new("bad", boundary, double.PositiveInfinity)], boundary));
        Assert.Throws<InvalidOperationException>(() => SiteUrbanMetricsEngine.Analyze([new SiteBuilding("bad", boundary, 10) { HolesM = [Box(90, 90, 20, 20)] }], boundary));
        SitePoint2D[] bowTie = [new(0, 0), new(10, 10), new(0, 10), new(10, 0), new(0, 0)];
        Assert.Throws<InvalidOperationException>(() => SiteUrbanMetricsEngine.Analyze([], bowTie));
    }

    internal static SitePoint2D[] Box(double x, double y, double width, double height) =>
        [new(x, y), new(x + width, y), new(x + width, y + height), new(x, y + height), new(x, y)];
}
