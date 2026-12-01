using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.OpenBim.Engines;
using MikiRhino.OpenBim.Models;
using static MikiRhino.OpenBim.Tests.PolygonGeometry2DTests;

namespace MikiRhino.OpenBim.Tests;
public class ProjectEngineTests
{
    internal static BuildingProject Project()
    {
        var ids = new[] { "ground", "upper", "top" };
        return new()
        {
            ProjectId = "school",
            Name = "School",
            Levels = ids.Select((id, i) => new Level(id, id, i * 3, Box(0, 0, 8, 4))).ToArray(),
            Spaces = ids.SelectMany((id, i) => new[]{new SpacePolygon(id+"-a",id,"A",Box(0,0,4,4),new(15,16,17),i==0),
                new SpacePolygon(id+"-b",id,"B",Box(4,0,4,4))}).ToArray(),
            Walls = ids.Select(id => new WallSegment(id + "-wall", id, new(4, 0), new(4, 4), 0.2, 3)).ToArray(),
            Openings = ids.Select(id => new Opening(id + "-door", id + "-wall", "door", 1, 0.9, 2)).ToArray(),
            Stairs = [new("stair1", "ground", "upper", ["ground-b", "upper-a"], 1.2), new("stair2", "upper", "top", ["upper-b", "top-a"], 1.2)],
            ComponentTypes = [new("desk", "Desk", 1, 0.8, 0.75)],
            Instances = [new("desk0", "ground", "desk", new(1, 1)), new("desk1", "upper", "desk", new(1, 1))]
        };
    }
    [Theory]
    [InlineData(1.0)]
    [InlineData(1000.0)]
    [InlineData(39.37007874015748)]
    public void NativeProfileDimensionsAndExtrusionHeightRecoverModelVolume(double unitsPerMetre)
    {
        var units = new ProjectUnits(unitsPerMetre);
        var nativeVolume = units.Length(3.0) * units.Length(0.2) * units.Length(2.75);
        Assert.Equal(1.65, units.VolumeM3(nativeVolume), 12);
        Assert.Equal(2.75 * unitsPerMetre, units.Length(2.75));
    }

    [Fact]
    public void MissingOriginCoordinateDoesNotSilentlyBecomeZero()
    {
        using var incomplete = JsonDocument.Parse("""{"projectId":"p","name":"P","levels":[{"id":"l","name":"L","elevationM":0,"envelope":[{"y":0},{"x":1,"y":0},{"x":0,"y":1}]}]}""");
        Assert.Throws<InvalidOperationException>(() => ProjectEngine.Parse(incomplete.RootElement));
    }
    [Fact]
    public void ThreeLevelsRoundTripWithStableFingerprintAndRejectedStaleRevision()
    {
        var p = Project();
        var parsed = ProjectEngine.Parse(JsonSerializer.SerializeToElement(p, ProjectEngine.Json));
        Assert.Equal(ProjectEngine.ComputeCanonicalFingerprint(p), ProjectEngine.ComputeCanonicalFingerprint(parsed));
        Assert.Throws<InvalidOperationException>(() => ProjectEngine.ApplyPatch(p, new(1)));
    }
    [Fact]
    public void PatchPropagatesOnlyToDependents()
    {
        var p = Project();
        var next = ProjectEngine.ApplyPatch(p, new(0, Levels: new([p.Levels[2] with { ElevationM = 7 }])));
        Assert.Equal(1, next.Project.Revision);
        Assert.Equal(new[] { "stair2", "top", "top-a", "top-b", "top-door", "top-wall" }, next.AffectedIds);
        Assert.Equal(6, p.Levels[2].ElevationM);
        var types = ProjectEngine.ApplyPatch(p, new(0, ComponentTypes: new([p.ComponentTypes[0] with { WidthM = 1.4 }])));
        Assert.Equal(new[] { "desk", "desk0", "desk1" }, types.AffectedIds);
    }
    [Fact]
    public void DetachedOpeningAndLandingReferencesRejectedAtomically()
    {
        var p = Project();
        Assert.Throws<InvalidOperationException>(() => ProjectEngine.ApplyPatch(p, new(0, Walls: new(Remove: ["ground-wall"]))));
        Assert.Throws<InvalidOperationException>(() => ProjectEngine.ApplyPatch(p, new(0, Spaces: new(Remove: ["ground-b"]))));
        Assert.Throws<InvalidOperationException>(() => ProjectEngine.ApplyPatch(p, new(0, Spaces: new([p.Spaces[0]], [p.Spaces[0].Id]))));
        Assert.Equal(0, p.Revision);
    }
    [Fact]
    public void CanonicalFingerprintIgnoresOrderAndRingStartButChangesWithGeometry()
    {
        var p = Project();
        var s = p.Spaces[0];
        var ring = s.Vertices.Reverse().ToArray();
        var reordered = p with { Spaces = p.Spaces.Skip(1).Append(s with { Vertices = ring.Skip(1).Append(ring[0]).ToArray() }).ToArray(), Levels = p.Levels.Reverse().ToArray() };
        Assert.Equal(ProjectEngine.ComputeCanonicalFingerprint(p), ProjectEngine.ComputeCanonicalFingerprint(reordered));
        Assert.NotEqual(ProjectEngine.ComputeCanonicalFingerprint(p), ProjectEngine.ComputeCanonicalFingerprint(p with { Walls = [] }));
    }
    [Fact]
    public void ToolSchemasAcceptTypedProjectsAndPatchesAndRejectUnversionedWrites()
    {
        var tools = OpenBimToolDefinitions.ForLocale();
        var tool = Assert.Single(tools, t => t.Name == "openbim_apply");
        Assert.True(tool.Destructive); Assert.False(tool.ReadOnly);
        var payload = JsonSerializer.SerializeToElement(new { project = Project() }, new JsonSerializerOptions(ProjectEngine.Json)
        { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
        Assert.True(ToolArgumentValidator.IsValid(payload, tool.Parameters));
        Assert.True(ToolArgumentValidator.IsValid(JsonDocument.Parse("""{"patch":{"expectedRevision":0,"spaces":{"remove":["id"]}}}""").RootElement, tool.Parameters));
        Assert.False(ToolArgumentValidator.IsValid(JsonDocument.Parse("""{"patch":{"spaces":{"remove":["id"]}}}""").RootElement, tool.Parameters));
        Assert.All(tools.Where(t => t.Name != "openbim_apply"), t => Assert.True(t.ReadOnly));
    }
    [Fact]
    public void OpenBimSkillShipsWithBothLocalesAndNativeToolGuidance()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MikiRhino.sln"))) dir = dir.Parent;
        var body = File.ReadAllText(Path.Combine(dir!.FullName, "skills", "builtin", "openbim", "SKILL.md"));
        Assert.Contains("slashCommand: /openbim", body);
        Assert.Contains("readOnly: false", body);
        Assert.All(OpenBimToolDefinitions.ForLocale(), tool => Assert.Contains(tool.Name, body));
    }
}
