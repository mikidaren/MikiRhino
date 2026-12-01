using MikiRhino.Tools.Sync.Engines;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Tools.Sync.Tests;

public sealed class SceneAuditEngineTests
{
    [Fact]
    public void EmptyLayersAccountForChildrenAndBlockDefinitionGeometry()
    {
        var scene = Fixture.Scene(layers: [new(Fixture.Id(1), "parent", "parent"),
            new(Fixture.Id(2), "child", "parent::child", Fixture.Id(1)), new(Fixture.Id(3), "empty", "empty")],
            objects: [Fixture.Object(10, 2) with { IsDefinitionObject = true }]);
        Assert.Equal([Fixture.Id(3)], SceneAuditEngine.Audit(scene).EmptyLayers);
    }

    [Fact]
    public void InvalidGeometryAndValidBrepsWithNakedEdgesRetainExactEvidence()
    {
        var report = SceneAuditEngine.Audit(Fixture.Scene(objects: [Fixture.Object(1) with { IsValid = false },
            Fixture.Object(2) with { NakedEdgeCount = 4 }, Fixture.Object(3)]));
        Assert.Equal([new GeometryIssue(Fixture.Id(1), false, 0), new(Fixture.Id(2), true, 4)], report.InvalidObjects);
    }

    [Fact]
    public void MicroGeometryUsesLengthSoNormalPlanarSurfacesAreNotFlagged()
    {
        var report = SceneAuditEngine.Audit(Fixture.Scene(objects: [
            Fixture.Object(1) with { BoundingBoxDiagonal = 0.0001, BoundingBoxVolume = 0 },
            Fixture.Object(2) with { BoundingBoxDiagonal = 10, BoundingBoxVolume = 0 },
            Fixture.Object(3) with { BoundingBoxDiagonal = double.NaN, BoundingBoxVolume = null }]));
        Assert.Equal([Fixture.Id(1)], report.MicroObjects);
    }

    [Fact]
    public void DuplicateDefinitionsUseGeometrySignaturesAndIgnoreBlankSignatures()
    {
        var report = SceneAuditEngine.Audit(Fixture.Scene(blocks: [
            new(Fixture.Id(4), "chair", "shape-b"), new(Fixture.Id(2), "chair-copy", "shape-a"),
            new(Fixture.Id(1), "chair", "shape-a"), new(Fixture.Id(5), "unknown", ""), new(Fixture.Id(6), "unknown2", "")]));
        Assert.Equal([Fixture.Id(1), Fixture.Id(2)], Assert.Single(report.DuplicateBlockGroups).DefinitionIds);
    }

    [Fact]
    public void UnnamedObjectsAndNamingViolationsAreDeterministic()
    {
        var report = SceneAuditEngine.Audit(Fixture.Scene(objects: [Fixture.Object(2) with { Name = "  " },
            Fixture.Object(1) with { Name = "Wall / A" }]));
        Assert.Equal([Fixture.Id(2)], report.UnnamedObjects);
        Assert.Equal([Fixture.Id(1), Fixture.Id(2)], report.NamingViolations.Select(x => x.EntityId));
    }
}

internal static class Fixture
{
    public static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:D12}");
    public static SceneObject Object(int n, int layer = 1) => new(Id(n), $"object-{n}", Id(layer), "layer", "Brep",
        BoundingBoxDiagonal: 1, GeometrySignature: $"geometry-{n}");
    public static SceneAuditInput Scene(IReadOnlyList<SceneLayer>? layers = null,
        IReadOnlyList<SceneObject>? objects = null, IReadOnlyList<SceneBlock>? blocks = null) =>
        new(42, "Meters", 0.001, layers ?? [], objects ?? [], blocks ?? []);
}
