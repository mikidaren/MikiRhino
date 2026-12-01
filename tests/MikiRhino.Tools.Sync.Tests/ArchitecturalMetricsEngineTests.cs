using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Sync.Engines;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Tools.Sync.Tests;

public sealed class ArchitecturalMetricsEngineTests
{
    [Fact]
    public void ClosedStepSlabCannotDiscardItsLowerUpwardFloorFace()
    {
        var footprint = FloorFootprintSelector.Select([new(50, 3, true), new(50, 4, true), new(100, 2.8, false)],
            isSolid: true, toleranceDocumentUnits: 0.001, maximumElevationDocumentUnits: 4);
        Assert.Null(footprint);
    }

    [Fact]
    public void FlatSlabRetainsAllCoplanarUpperFacesAndIgnoresItsLowerBottom()
    {
        var footprint = FloorFootprintSelector.Select([new(50, 3, true), new(50, 3, true), new(100, 2.8, false)],
            isSolid: true, toleranceDocumentUnits: 0.001, maximumElevationDocumentUnits: 3);
        Assert.NotNull(footprint);
        Assert.Equal(100, footprint.AreaDocumentUnitsSquared);
        Assert.Equal(3, footprint.ElevationDocumentUnits);
    }

    [Theory]
    [InlineData("Millimeters", 1000000, 1)]
    [InlineData("Centimeters", 10000, 1)]
    [InlineData("Meters", 1, 1)]
    [InlineData("Feet", 1, 0.09290304)]
    public void AreasAreConvertedFromDocumentUnitsExactlyOnce(string units, double raw, double expected)
    {
        var report = ArchitecturalMetricsEngine.ComputeGfa(new(units, [Floor(1, raw, 0)]));
        Assert.Equal(expected, report.TotalGfaM2!.Value, 10);
    }

    [Fact]
    public void AlreadyNormalizedAreasAreNotConvertedAgain()
    {
        var report = ArchitecturalMetricsEngine.ComputeGfa(new("Millimeters", [new(Fixture.Id(1), AreaM2: 12, ElevationDocumentUnits: 3000)]));
        Assert.Equal(12, report.TotalGfaM2);
        Assert.Equal(1, Assert.Single(report.PerLevelAreas).Level);
    }

    [Fact]
    public void SimultaneousRawAndSiAreasAreRejectedAsAmbiguous()
    {
        var report = ArchitecturalMetricsEngine.ComputeGfa(new("Meters", [new(Fixture.Id(1), AreaDocumentUnitsSquared: 12, AreaM2: 12, ElevationDocumentUnits: 0)]));
        Assert.Null(report.TotalGfaM2);
        Assert.Contains(report.Warnings, x => x.Code == "sync.metrics.ambiguousArea");
    }

    [Fact]
    public void MultipleLevelsAndBasementsUseExplicitMetreBands()
    {
        var report = ArchitecturalMetricsEngine.ComputeGfa(new("Millimeters", [Floor(1, 100000000, -3000),
            Floor(2, 20000000, 0), Floor(3, 30000000, 200), Floor(4, 80000000, 3000)]));
        Assert.Equal([-1L, 0L, 1L], report.PerLevelAreas.Select(x => x.Level));
        Assert.Equal([100d, 50d, 80d], report.PerLevelAreas.Select(x => x.AreaM2));
        Assert.Equal(230, report.TotalGfaM2);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1)]
    public void UnmeasuredAreasRemainUnknownAndSerializeAsFiniteJson(double invalid)
    {
        var report = ArchitecturalMetricsEngine.ComputeGfa(new("Meters", [Floor(1, invalid, 0)]));
        Assert.Null(report.TotalGfaM2);
        Assert.NotEmpty(report.Warnings);
        Assert.DoesNotContain("NaN", JsonSerializer.Serialize(report));
    }

    [Fact]
    public void UnsupportedUnitsAreNotSilentlyAssumedToBeMetres()
    {
        var report = ArchitecturalMetricsEngine.ComputeGfa(new("CustomUnits", [Floor(1, 100, 0)]));
        Assert.Null(report.TotalGfaM2);
        Assert.Contains(report.Warnings, x => x.Code == "sync.metrics.unsupportedUnits");
    }

    [Fact]
    public void PartialMeasurementsAreExplicitlyMarkedIncomplete()
    {
        var gfa = ArchitecturalMetricsEngine.ComputeGfa(new("Meters", [Floor(1, 12, 0), Floor(2, double.NaN, 0)]));
        Assert.Equal(12, gfa.TotalGfaM2);
        Assert.False(gfa.IsComplete);
        var wwr = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 100, "wall", new(0, 1, 0)),
            Face(2, 30, "glazing", new(0, 1, 0)), Face(3, 25, "glazing", new(0, 0, 0))]));
        Assert.Equal(0.3, wwr.OverallWwr);
        Assert.False(wwr.IsComplete);
    }

    [Fact]
    public void OverflowCannotProduceInfinityInReports()
    {
        var report = ArchitecturalMetricsEngine.ComputeGfa(new("Meters", [Floor(1, double.MaxValue, 0), Floor(2, double.MaxValue, 0)]));
        Assert.Null(report.TotalGfaM2);
        Assert.Contains(report.Warnings, x => x.Code == "sync.metrics.overflow");
        _ = JsonSerializer.Serialize(report);
    }

    [Fact]
    public void OverflowAcrossOrientationBinsIsReportedAsIncomplete()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, double.MaxValue, "wall", new(0, 1, 0)),
            Face(2, double.MaxValue, "wall", new(1, 0, 0))]));
        Assert.Null(report.OverallWwr);
        Assert.False(report.IsComplete);
        Assert.Contains(report.Warnings, x => x.Code == "sync.metrics.overflow");
        _ = JsonSerializer.Serialize(report);
    }

    [Fact]
    public void OrientationBinsAndViolationIdsIncludeOnlyContributingFacadeObjects()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 100, "wall", new(0, 1, 0)),
            Face(2, 62, "glazing", new(0, 1, 0)), Face(3, 100, "wall", new(1, 0, 0)),
            Face(4, 20, "glazing", new(1, 0, 0)), Face(5, 100, "wall", new(0, -1, 0)),
            Face(6, 100, "wall", new(-1, 0, 0)), Face(7, 100, "wall", new(0, 0, 1))]));
        Assert.Equal(["N", "E", "S", "W", "Roof"], report.OrientationBreakdown.Select(x => x.Orientation));
        Assert.Equal(0.62, report.OrientationBreakdown[0].Wwr);
        Assert.Equal([Fixture.Id(1), Fixture.Id(2)], report.ViolatingObjectIds);
        Assert.Equal(0.164, report.OverallWwr);
    }

    [Fact]
    public void ExplicitOrientationHintOverridesGeometricFaceOrientation()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 10, "wall", new(0, -1, 0)) with { OrientationHint = "N", OrientationSource = "userText:miki:orientation" },
            Face(2, 5, "glazing", new(0, 1, 0))]));
        Assert.Equal(0.5, report.OrientationBreakdown[0].Wwr);
        Assert.Equal("userText:miki:orientation", report.Evidence[0].OrientationSource);
    }

    [Fact]
    public void EqualAxesAndDownwardRoofNormalsHaveStableBins()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 10, "wall", new(1, 1, 0)),
            Face(2, 10, "wall", new(0, 0, -5))]));
        Assert.Equal(10, report.OrientationBreakdown[0].WallAreaM2);
        Assert.Equal(10, report.OrientationBreakdown[4].WallAreaM2);
    }

    [Fact]
    public void OpaqueWallConventionAddsGlazingToDenominator()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 38, "wall", new(0, 1, 0)), Face(2, 62, "glazing", new(0, 1, 0))], WallAreaIncludesGlazing: false));
        Assert.Equal(0.62, report.OverallWwr);
        Assert.Equal(100, report.OrientationBreakdown[0].GrossWallAreaM2);
    }

    [Fact]
    public void ExplicitZeroOpaqueWallAllowsACompleteCurtainWallRatio()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 0, "wall", new(0, 1, 0)),
            Face(2, 100, "glazing", new(0, 1, 0))], WallAreaIncludesGlazing: false));
        Assert.Equal(1, report.OverallWwr);
        Assert.Equal([Fixture.Id(1), Fixture.Id(2)], report.ViolatingObjectIds);
        Assert.Empty(report.Warnings);
    }

    [Fact]
    public void OpaqueConventionStillRequiresAnExplicitWallSample()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 100, "glazing", new(0, 1, 0))], WallAreaIncludesGlazing: false));
        Assert.Null(report.OverallWwr);
        Assert.Contains(report.Warnings, x => x.Code == "sync.metrics.missingWall");
    }

    [Fact]
    public void OrphanGlazingAndMissingNormalsDoNotFabricateRatios()
    {
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 62, "glazing", new(0, 1, 0)), Face(2, 10, "wall", new(0, 0, 0))]));
        Assert.Null(report.OverallWwr);
        Assert.Null(report.OrientationBreakdown[0].Wwr);
        Assert.Contains(report.Warnings, x => x.Code == "sync.metrics.missingWall");
        Assert.Contains(report.Warnings, x => x.Code == "sync.metrics.orientationUnknown");
        Assert.Empty(report.ViolatingObjectIds);
    }

    [Fact]
    public void ThresholdBoundaryDoesNotViolateAndRepeatedIdsAreDeduplicated()
    {
        var north = new CadPoint(0, 1, 0);
        var report = ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [Face(1, 50, "wall", north),
            Face(1, 50, "wall", north) with { FaceIndex = 1 }, Face(2, 45, "glazing", north)]));
        Assert.Empty(report.ViolatingObjectIds);
        Assert.Equal([Fixture.Id(1), Fixture.Id(2)], report.OrientationBreakdown[0].ObjectIds);
    }

    [Fact]
    public void InvalidParametersAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ArchitecturalMetricsEngine.ComputeGfa(new("Meters", [], 0)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [], -0.1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ArchitecturalMetricsEngine.ComputeWwr(new("Meters", [], double.NaN)));
    }

    private static MetricSurface Floor(int id, double raw, double z) => new(Fixture.Id(id), raw, ElevationDocumentUnits: z, RoleTag: "floor");
    private static MetricSurface Face(int id, double raw, string role, CadPoint normal) => new(Fixture.Id(id), raw, Normal: normal, RoleTag: role, RoleSource: "layer", LayerPath: role);
}
