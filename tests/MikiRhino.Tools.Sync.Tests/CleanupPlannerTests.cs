using System.Text.Json;
using MikiRhino.Tools.Sync.Engines;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Tools.Sync.Tests;

public sealed class CleanupPlannerTests
{
    [Fact]
    public void PackSchemasKeepReadOnlyToolsSeparateFromDestructiveApply()
    {
        Assert.Equal(["sync_audit_scene", "sync_plan_cleanup", "sync_apply_cleanup", "sync_compute_gfa", "sync_compute_wwr"],
            SyncToolDefinitions.All.Select(x => x.Name));
        foreach (var tool in SyncToolDefinitions.All)
        {
            Assert.Equal(tool.Name != "sync_apply_cleanup", tool.ReadOnly);
            Assert.Equal(tool.Name == "sync_apply_cleanup", tool.Destructive);
            Assert.False(tool.Parameters.GetProperty("additionalProperties").GetBoolean());
        }
        var apply = Assert.Single(SyncToolDefinitions.All, x => x.Name == "sync_apply_cleanup");
        Assert.Equal("planHash", Assert.Single(apply.Parameters.GetProperty("required").EnumerateArray()).GetString());
        Assert.Single(apply.Parameters.GetProperty("properties").EnumerateObject());
        var wwr = Assert.Single(SyncToolDefinitions.All, x => x.Name == "sync_compute_wwr");
        Assert.Equal("boolean", wwr.Parameters.GetProperty("properties").GetProperty("wallAreaIncludesGlazing").GetProperty("type").GetString());
        Assert.Contains("gross", wwr.Description);
        Assert.NotEqual(wwr.Description, SyncToolDefinitions.ForLocale("zh-CN").Single(x => x.Name == wwr.Name).Description);
    }

    [Fact]
    public void DefaultCurrentParentsAndReferenceLayersArePreserved()
    {
        var plan = CleanupPlanner.Build(Fixture.Scene(layers: [new(Fixture.Id(1), "Default", "Default"),
            new(Fixture.Id(2), "Current Layer", "Current Layer", IsCurrent: true),
            new(Fixture.Id(3), "Parent Layer", "Parent Layer"), new(Fixture.Id(4), "child", "Parent Layer::child", Fixture.Id(3)),
            new(Fixture.Id(5), "Reference Layer", "Reference Layer", IsReference: true)]));
        Assert.Equal([Fixture.Id(4)], plan.LayerDeletes);
        Assert.Empty(plan.LayerRenames);
    }

    [Fact]
    public void NameCollisionsReserveExistingNamesAndNeverCreateRenameCycles()
    {
        var scene = Fixture.Scene(layers: [new(Fixture.Id(3), "wall-a", "wall-a"),
            new(Fixture.Id(2), "Wall A", "Wall A"), new(Fixture.Id(1), "Wall_A", "Wall_A")],
            objects: [Fixture.Object(10, 1), Fixture.Object(11, 2), Fixture.Object(12, 3)]);
        var plan = CleanupPlanner.Build(scene);
        Assert.Equal(["wall-a-2", "wall-a-3"], plan.LayerRenames.Select(x => x.NewName));
        Assert.DoesNotContain(plan.LayerRenames, x => x.OriginalName == x.NewName);
        Assert.True(CleanupPlanner.Matches(scene, plan));
    }

    [Fact]
    public void PlanAndHashAreStableUnderEnumerationOrder()
    {
        var scene = Fixture.Scene(layers: [new(Fixture.Id(2), "Second Layer", "Second Layer"), new(Fixture.Id(1), "First Layer", "First Layer")],
            objects: [Fixture.Object(5, 2) with { Name = "" }, Fixture.Object(4, 1) with { Name = "Wall / A" }]);
        Assert.Equal(JsonSerializer.Serialize(CleanupPlanner.Build(scene)), JsonSerializer.Serialize(CleanupPlanner.Build(scene with
        { Layers = scene.Layers.Reverse().ToArray(), Objects = scene.Objects.Reverse().ToArray() })));
    }

    [Theory]
    [InlineData("clean", "external-walls")]
    [InlineData("aia", "A-WALL-EXTERNAL-WALLS")]
    [InlineData("iso13567", "A-EXTERNAL-WALLS-M")]
    public void PresetsCreateStableNamesWithoutChangingParentIdentity(string preset, string expected)
    {
        var plan = CleanupPlanner.Build(Fixture.Scene(layers: [new(Fixture.Id(1), "External Walls", "External Walls")],
            objects: [Fixture.Object(2)]), preset);
        Assert.Equal(expected, Assert.Single(plan.LayerRenames).NewName);
    }

    [Fact]
    public void ExistingAiaAndIsoNamesAreIdempotent()
    {
        foreach (var (preset, name) in new[] { ("aia", "A-WALL-EXTERNAL-WALLS"), ("iso13567", "A-EXTERNAL-WALLS-M") })
            Assert.Empty(CleanupPlanner.Build(Fixture.Scene(layers: [new(Fixture.Id(1), name, name)], objects: [Fixture.Object(2)]), preset).LayerRenames);
    }

    [Fact]
    public void ExistingObjectNamesAndDefinitionMembersArePreservedWhenNamingUnnamedObjects()
    {
        var plan = CleanupPlanner.Build(Fixture.Scene(objects: [Fixture.Object(1) with { Name = "brep-2" },
            Fixture.Object(2) with { Name = "" }, Fixture.Object(3) with { Name = "", IsDefinitionObject = true },
            Fixture.Object(4) with { Name = "", CanModify = false }]));
        var rename = Assert.Single(plan.ObjectRenames);
        Assert.Equal(Fixture.Id(2), rename.ObjectId);
        Assert.NotEqual("brep-2", rename.NewName);
    }

    [Fact]
    public void EveryRelevantSceneChangeInvalidatesPlan()
    {
        var scene = Fixture.Scene(objects: [Fixture.Object(1)]);
        var plan = CleanupPlanner.Build(scene);
        Assert.False(CleanupPlanner.Matches(scene with { DocumentSerial = 43 }, plan));
        Assert.False(CleanupPlanner.Matches(scene with { Units = "Millimeters" }, plan));
        Assert.False(CleanupPlanner.Matches(scene with { Tolerance = 0.1 }, plan));
        Assert.False(CleanupPlanner.Matches(scene with { SourceFingerprint = "edited material" }, plan));
        Assert.False(CleanupPlanner.Matches(scene with { Objects = [scene.Objects[0] with { GeometrySignature = "changed" }] }, plan));
        Assert.False(CleanupPlanner.Matches(scene with { Objects = [scene.Objects[0] with { AttributesSignature = "changed" }] }, plan));
    }

    [Fact]
    public void TamperingWithAnOperationOrHashIsRejected()
    {
        var scene = Fixture.Scene(layers: [new(Fixture.Id(1), "empty", "empty")]);
        var plan = CleanupPlanner.Build(scene);
        Assert.False(CleanupPlanner.Matches(scene, plan with { LayerDeletes = [Fixture.Id(99)] }));
        Assert.False(CleanupPlanner.Matches(scene, plan with { PlanHash = new string('0', 64) }));
    }

    [Fact]
    public void ConsolidationsSelectDeterministicTargetsAndProtectReferences()
    {
        var plan = CleanupPlanner.Build(Fixture.Scene(blocks: [new(Fixture.Id(3), "copy", "same"),
            new(Fixture.Id(1), "original", "same"), new(Fixture.Id(2), "reference", "same", CanModify: false)]));
        Assert.Equal(new(Fixture.Id(3), Fixture.Id(1)), Assert.Single(plan.BlockConsolidations));
    }

    [Fact]
    public void ConsolidationsCannotIntroduceNestedReferenceCycles()
    {
        var plan = CleanupPlanner.Build(Fixture.Scene(blocks: [
            new(Fixture.Id(1), "a", "same", ReferencedDefinitionIds: [Fixture.Id(3)]),
            new(Fixture.Id(2), "b", "same"), new(Fixture.Id(3), "c", "different", ReferencedDefinitionIds: [Fixture.Id(2)])]));
        Assert.Empty(plan.BlockConsolidations);
    }

    [Fact]
    public void UnknownRulePresetIsRejected() => Assert.Throws<ArgumentException>(() => CleanupPlanner.Build(Fixture.Scene(), "invented"));
}
