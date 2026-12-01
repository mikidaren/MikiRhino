using MikiRhino.OpenBim.Engines;
using MikiRhino.OpenBim.Models;
using static MikiRhino.OpenBim.Tests.PolygonGeometry2DTests;
using static MikiRhino.OpenBim.Tests.ProjectEngineTests;

namespace MikiRhino.OpenBim.Tests;
public class SpatialReviewEngineTests
{
    [Theory]
    [InlineData(1.2, 1.4, false)]
    [InlineData(1.005, 1.25, true)]
    public void ConcaveDoorApproachRequiresOneContinuousClearInterval(double lo, double hi, bool reachable)
    {
        var p = Project();
        p.Spaces[5] = p.Spaces[5] with
        {
            Vertices = [new(4, 0), new(8, 0), new(8, 4), new(4, 4),
                new(4, hi), new(5, hi), new(5, lo), new(4, lo)]
        };
        var report = SpatialReviewEngine.Review(p);
        Assert.Equal(reachable, !report.CirculationFindings.Any(f => f.ElementIds.Contains("top-b")));
        Assert.Equal(reachable, !report.OpeningFindings.Any(f => f.ElementIds.Contains("top-door")));
    }

    [Fact]
    public void PassesConnectedThreeStoreysAndReportsDesignDisclaimer()
    {
        var report = SpatialReviewEngine.Review(Project());
        Assert.True(report.Passed);
        Assert.Empty(report.FailingElementIds);
        Assert.Contains("fire-egress", report.Disclaimer);
        Assert.Contains("消防", SpatialReviewEngine.Review(Project(), "zh-CN").Disclaimer);
    }
    [Theory]
    [InlineData(0.59, 2.0)]
    [InlineData(0.9, 1.79)]
    public void ImpassableOpeningCutsOffExactUpperSpaces(double width, double height)
    {
        var p = Project();
        p.Openings[1] = p.Openings[1] with { ClearWidthM = width, ClearHeightM = height };
        var report = SpatialReviewEngine.Review(p);
        Assert.Equal("upper-door", Assert.Single(report.OpeningFindings).ElementIds.Single());
        Assert.Equal(new[] { "top-a", "top-b", "upper-b" }, report.CirculationFindings.SelectMany(f => f.ElementIds));
    }
    [Fact]
    public void ObstructingWallSplitsClearWidthAndRemovesCirculationEdge()
    {
        var p = Project();
        var partition = new WallSegment("partition", "top", new(3, 1.45), new(5, 1.45), 0.2, 3);
        var report = SpatialReviewEngine.Review(p with { Walls = [.. p.Walls, partition] });
        var failure = Assert.Single(report.OpeningFindings, f => f.Code == "opening.obstructed");
        Assert.Equal("top-door", Assert.Single(failure.ElementIds));
        Assert.Equal(0.35, failure.Measured!.Value, 8);
        Assert.Equal("top-b", Assert.Single(report.CirculationFindings).ElementIds.Single());
    }
    [Fact]
    public void AbsentStairMakesEntireTopUnreachable()
    {
        var p = Project();
        var report = SpatialReviewEngine.Review(p with { Stairs = [p.Stairs[0]] });
        Assert.Equal(new[] { "top-a", "top-b" }, report.FailingElementIds);
    }
    [Fact]
    public void AreaOverlapAndEnvelopeFindingsCarryExactIdsAndMeasurements()
    {
        var p = Project();
        p.Spaces[0] = p.Spaces[0] with { TargetAreaM2 = new(1, 2, 3) };
        p.Spaces[1] = p.Spaces[1] with { Vertices = Box(3, 0, 6, 4), TargetAreaM2 = new(30, 35, 40) };
        var report = SpatialReviewEngine.Review(p);
        Assert.Equal(new double?[] { 16, 24 }, report.AreaFindings.Select(f => f.Measured));
        Assert.Contains(report.OverlapFindings, f => f.Code == "space.outsideEnvelope" && f.ElementIds.SequenceEqual(["ground-b", "ground"]));
        Assert.Contains(report.OverlapFindings, f => f.Code == "space.overlap" && f.Measured == 4);
    }
    [Fact]
    public void DetectsWallClashWithoutFlaggingPerpendicularEndJunction()
    {
        var p = Project();
        var w = p.Walls[0];
        var crossing = w with { Id = "clash", Start = new(0, 2), End = new(8, 2) };
        var joined = w with { Id = "end", Start = new(0, 0), End = w.Start };
        var report = SpatialReviewEngine.Review(p with { Walls = [w, crossing, joined], Openings = [p.Openings[0]] });
        Assert.Equal(new[] { "clash", "ground-wall" }, Assert.Single(report.OverlapFindings, f => f.Code == "wall.clash").ElementIds);
    }
}
