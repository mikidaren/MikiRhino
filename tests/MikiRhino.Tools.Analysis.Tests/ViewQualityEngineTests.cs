using MikiRhino.Tools.Analysis.Engines;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Tests;

public sealed class ViewQualityEngineTests
{
    private static readonly ViewQualityRequest Request = new([new("eye",new(0,0,1),new(0,0,1))],64);

    [Fact]
    public async Task OpenSkyAndFourWallsMatchProjectedSkyAperture()
    {
        var engine = new ViewQualityEngine();
        var clear = await engine.AnalyzeAsync(Request, new BoxScene(), default);
        Assert.Equal(1, clear.MeanSkyViewFactor, 10); Assert.Equal(100, clear.MeanOpennessPct); Assert.Null(clear.MeanLandmarkPct);
        var walls = new BoxScene((new(-2,-2,0),new(-1,2,2)), (new(1,-2,0),new(2,2,2)),
            (new(-2,-2,0),new(2,-1,2)), (new(-2,1,0),new(2,2,2)));
        var report = await engine.AnalyzeAsync(Request, walls, default);
        // Parallel differential receiver to a square of half-width 1 at separation 1:
        // F = 4/pi * atan(1/sqrt(2))/sqrt(2) = 0.5541; allow finite angular quadrature error.
        Assert.InRange(report.MeanSkyViewFactor, 0.50, 0.61);
        Assert.Equal(0, report.MeanOpennessPct); Assert.Equal(128, walls.Rays);
        Assert.Equal(report.MeanSkyViewFactor, (await engine.AnalyzeAsync(Request, walls, default)).MeanSkyViewFactor);
    }

    [Fact]
    public async Task LandmarkSegmentEndsAtTarget()
    {
        var walls = new BoxScene((new(2,-1,0),new(3,1,2)));
        var report = await new ViewQualityEngine().AnalyzeAsync(Request with {TargetLandmarks=[new(1,0,1),new(5,0,1)]},walls,default);
        Assert.Equal(50, report.MeanLandmarkPct);
        Assert.Equal(130, walls.Rays);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ViewQualityEngine().AnalyzeAsync(Request with {RayCount=65},walls,default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ViewQualityEngine().AnalyzeAsync(Request with {TargetLandmarks=Enumerable.Repeat(Request.SamplePoints[0].Position,33).ToArray()},walls,default));
    }
}
