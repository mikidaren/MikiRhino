using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Site.Engines;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Tests;

public sealed class RoadSurfacePlannerTests
{
    [Fact]
    public void MetricStripHasExactWidthAndClosedRing()
    {
        var plan = RoadSurfacePlanner.Plan(new SiteRoad([new(0, 0), new(10, 0)], "residential", 7));
        var ring = Assert.Single(plan.Strips);
        Assert.Equal(7, plan.WidthM);
        Assert.Equal(.02, plan.ElevationM);
        Assert.Equal(ring[0], ring[^1]);
        Assert.Equal(7, ring.Max(p => p.Y) - ring.Min(p => p.Y));
        Assert.Equal(10, ring.Max(p => p.X) - ring.Min(p => p.X));
        Assert.Empty(plan.RoundJoins);
    }

    [Fact]
    public void FootwayWidthIsCappedAndTurnHasRoundJoin()
    {
        var plan = RoadSurfacePlanner.Plan(new SiteRoad([new(0, 0), new(10, 0), new(10, 10)], "footway", 18), .1);
        Assert.Equal(2.2, plan.WidthM);
        Assert.Equal(2, plan.Strips.Count);
        Assert.Equal(new SitePoint2D(10, 0), Assert.Single(plan.RoundJoins));
    }

    [Fact]
    public void RoadSurfaceOptionsDefaultOnAndSchemaRejectsOutOfRange()
    {
        var schema = SiteToolDefinitions.ForLocale().Single(t => t.Name == "site_fetch_osm").Parameters;
        Assert.Equal(new RoadSurfaceOptions(), RoadSurfaceOptions.Read(JsonSerializer.SerializeToElement(new { })));
        var disabled = JsonSerializer.SerializeToElement(new { createRoadSurfaces = false, roadSurfaceElevationM = -0.5 });
        Assert.True(ToolArgumentValidator.IsValid(disabled, schema));
        Assert.Equal(new RoadSurfaceOptions(false, -.5), RoadSurfaceOptions.Read(disabled));
        Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new { roadSurfaceElevationM = 2.1 }), schema));
    }
}
