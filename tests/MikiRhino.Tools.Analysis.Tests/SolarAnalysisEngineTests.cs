using MikiRhino.Tools.Analysis.Engines;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Tests;

public sealed class SolarAnalysisEngineTests
{
    private static readonly AnalysisSamplePoint A = new("court", new(0,0,1), new(0,0,1));
    private static readonly SolarAnalysisRequest Winter = new(51.507, 0, 0, 12, 21, 10, 14, 15, 2,
        [A, new("open", new(100,0,1), new(0,0,1))]);

    [Fact]
    public async Task TallSouthTowerShadowsOneOfTwoCourtyards()
    {
        var engine = new SolarAnalysisEngine();
        var clear = await engine.AnalyzeAsync(Winter, new BoxScene(), default);
        var scene = new BoxScene((new(-20,-10,0),new(20,-3,50)));
        var shadow = await engine.AnalyzeAsync(Winter, scene, default);
        Assert.Equal(4, clear.MeanHours); Assert.Equal(100, clear.ComplianceRatePct);
        Assert.Equal(0, shadow.MinHours); Assert.Equal(4, shadow.MaxHours); Assert.Equal(2, shadow.MeanHours);
        Assert.Equal(50, shadow.ComplianceRatePct); Assert.Equal(32, scene.Rays);
        Assert.Equal(new[] { "court", "open" }, shadow.HudSuggestions.Select(h => h.PointId));
        Assert.NotEqual(shadow.PointResults[0].Color, shadow.PointResults[1].Color);
    }

    [Fact]
    public async Task NoRaysForNightOrBackfacesAndNoDuplicatedEndpoint()
    {
        var engine = new SolarAnalysisEngine();
        var scene = new BoxScene();
        var empty = await engine.AnalyzeAsync(Winter with {EndHour=Winter.StartHour}, scene, default);
        Assert.Equal(0, empty.MeanHours); Assert.Equal(0, empty.ComplianceRatePct);
        var night = await engine.AnalyzeAsync(Winter with {StartHour=0,EndHour=2}, scene, default);
        Assert.Equal(0, night.MaxHours);
        await engine.AnalyzeAsync(Winter with {SamplePoints=[A with { Normal=new(0,0,-3) }]}, scene, default);
        Assert.Equal(0, scene.Rays);
        var sample = Winter with { LatitudeDeg = 0, LongitudeDeg = 180, UtcOffsetHours = 14, Month = 1, Day = 1,
            StartHour = 8, EndHour = 9, StepMinutes = 15, SamplePoints = [A] };
        var local = await engine.AnalyzeAsync(sample, scene, default);
        var utc = await engine.AnalyzeAsync(sample with { UtcOffsetHours = 0, Year = 2023, Month = 12, Day = 31, StartHour = 18, EndHour = 19 }, scene, default);
        Assert.Equal(local.MeanHours, utc.MeanHours);
        Assert.InRange(local.MeanHours, 0.25, 1);
    }

    [Fact]
    public async Task EnforcesDateIntervalAndPointCapsBeforeCasting()
    {
        var engine = new SolarAnalysisEngine();
        var scene = new BoxScene();
        var over = await Assert.ThrowsAsync<InvalidOperationException>(() => engine.AnalyzeAsync(Winter with {StartHour=0,EndHour=24}, scene, default));
        Assert.Equal("analysis.intervals", over.Data["i18nKey"]);
        foreach (var bad in new[] { Winter with {Month=2,Day=30}, Winter with {SamplePoints=[A,A]},
            Winter with {SamplePoints=[A with {Normal=new(0,0,0)}]}, Winter with {UtcOffsetHours=double.NaN},
            Winter with {SamplePoints=Enumerable.Repeat(A,2501).ToArray()} })
            await Assert.ThrowsAsync<InvalidOperationException>(() => engine.AnalyzeAsync(bad, scene, default));
        Assert.Equal(0, scene.Rays);
        var allDay = await engine.AnalyzeAsync(Winter with {StartHour=0,EndHour=24,StepMinutes=60}, scene, default);
        Assert.InRange(allDay.MaxHours, 1, 24);
    }
}
