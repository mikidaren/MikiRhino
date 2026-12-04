using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Tests;

public sealed class ProjectBrainVerifierTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    public void Dispose() => Directory.Delete(root, true);

    private string Model(string relative)
    {
        var path = Path.Combine(root, relative);
        File.WriteAllText(path, "membership fixture only");
        return path;
    }

    private static ProjectBrainDraft Rule(string key, string metric, string op, double threshold,
        ProjectKnowledgeKind kind = ProjectKnowledgeKind.UserRequirement) =>
        new(key, kind, key, threshold.ToString(System.Globalization.CultureInfo.InvariantCulture), "", "Approved brief", false, [])
        { Constraint = new(metric, op, threshold) };

    [Fact]
    public void HongKongHousingRejectsHeightAndFarViolationsAndDoesNotInventFloorMeasurements()
    {
        var a = Model("a.3dm");
        var b = Model("b.3dm");
        var init = ProjectBrainStore.Initialize(a, ["b.3dm"]);
        var h = ProjectBrainStore.Record(a, init.ProjectId, init.Revision, Rule("height", "max_height_m", "<=", 100));
        var floor = ProjectBrainStore.Record(a, init.ProjectId, h.Revision, Rule("floor", "floor_height_m", "==", 3));
        var far = ProjectBrainStore.Record(a, init.ProjectId, floor.Revision, Rule("far", "max_far", "<=", 5));
        ProjectBrainStore.Record(a, init.ProjectId, far.Revision, Rule("guess", "min_clearance_m", ">=", 6, ProjectKnowledgeKind.AiAssumption));
        var report = ProjectBrainStore.Verify(b, new Dictionary<string, double> { ["max_height_m"] = 101, ["max_far"] = 5.2 });
        Assert.False(report.CanAccept);
        Assert.Equal("FAIL", report.Status);
        Assert.Equal(3, report.ContractChecks.Length);
        var height = Assert.Single(report.ContractChecks, x => x.Key == "height");
        Assert.Equal("FAIL", height.Status); Assert.Equal(101d, height.Actual);
        Assert.Contains("Reduce", height.FixHint);
        Assert.Equal("FAIL", Assert.Single(report.ContractChecks, x => x.Key == "far").Status);
        var missing = Assert.Single(report.ContractChecks, x => x.Key == "floor");
        Assert.Equal("UNMEASURED", missing.Status); Assert.Null(missing.Actual);
        Assert.Contains("actual", missing.FixHint);
        var pass = ProjectBrainStore.Verify(b, new Dictionary<string, double>
            { ["max_height_m"] = 100, ["max_far"] = 5, ["floor_height_m"] = 3 }, nativeHeight: true);
        Assert.True(pass.CanAccept);
        Assert.Equal("PASS", pass.Status);
        Assert.All(pass.ContractChecks, c => Assert.Equal("PASS", c.Status));
        Assert.Equal("native-bounding-box", Assert.Single(pass.ContractChecks, c => c.Key == "height").MeasurementSource);
        Assert.Equal("caller-supplied", Assert.Single(pass.ContractChecks, c => c.Key == "far").MeasurementSource);
    }

    [Theory]
    [InlineData("<=", 5, "PASS")]
    [InlineData("<", 5, "FAIL")]
    [InlineData(">=", 5, "PASS")]
    [InlineData(">", 5, "FAIL")]
    [InlineData("==", 5, "PASS")]
    [InlineData("==", 5.001, "FAIL")]
    public void ComparisonsAreDeterministic(string op, double actual, string expected)
    {
        var a = Model("a.3dm");
        var init = ProjectBrainStore.Initialize(a, []);
        ProjectBrainStore.Record(a, init.ProjectId, init.Revision, Rule("ratio", "max_far", op, 5));
        var result = ProjectBrainStore.Verify(a, new Dictionary<string, double> { ["max_far"] = actual });
        Assert.Equal(expected, Assert.Single(result.ContractChecks).Status);
        Assert.Equal(expected == "PASS", result.CanAccept);
    }

    [Fact]
    public void MissingCustomAndConflictingStructuredRequirementsAreNotAccepted()
    {
        var a = Model("a.3dm");
        var init = ProjectBrainStore.Initialize(a, []);
        var first = ProjectBrainStore.Record(a, init.ProjectId, init.Revision, Rule("setback", "custom", ">=", 5));
        var missing = ProjectBrainStore.Verify(a, new Dictionary<string, double>());
        Assert.False(missing.CanAccept);
        Assert.Equal("UNMEASURED", missing.Status);
        var second = ProjectBrainStore.Record(a, init.ProjectId, first.Revision,
            Rule("setback", "custom", ">=", 6) with { Value = "5" });
        var conflict = ProjectBrainStore.Verify(a, new Dictionary<string, double> { ["custom:setback"] = 7 });
        Assert.Equal("FAIL", conflict.Status);
        Assert.False(conflict.CanAccept);
        Assert.Equal("setback", Assert.Single(conflict.ConflictKeys));
        Assert.All(conflict.ContractChecks, x => Assert.Equal("PASS", x.Status));
        Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Record(a, init.ProjectId, second.Revision,
            Rule("bad", "max_far", "<=", double.NaN)));
        Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Verify(a,
            new Dictionary<string, double> { ["max_far"] = double.PositiveInfinity }));
    }

    [Fact]
    public void VerifyUsesAllApplicableRulesRatherThanThePromptBudgetAndLegacyRecordsStillLoad()
    {
        var a = Model("a.3dm");
        var init = ProjectBrainStore.Initialize(a, []);
        var revision = init.Revision;
        for (var i = 0; i < 65; i++)
            revision = ProjectBrainStore.Record(a, init.ProjectId, revision, Rule("key" + i, "max_far", "<=", 5)).Revision;
        ProjectBrainStore.Record(a, init.ProjectId, revision,
            new("legacy", ProjectKnowledgeKind.UserRequirement, "Legacy text", "Keep", "", "Brief", false, []));
        Assert.Throws<InvalidDataException>(() => ProjectBrainStore.Query(a, maxEntries: 64, maxBytes: 32768));
        var report = ProjectBrainStore.Verify(a, new Dictionary<string, double> { ["max_far"] = 5 });
        Assert.Equal(65, report.ContractChecks.Length);
        Assert.True(report.CanAccept);
        Assert.Null(Assert.Single(new ProjectManifestStore(root).Load().Brain!.Entries, x => x.Key == "legacy").Constraint);
    }

    [Fact]
    public void StructuredSchemaAcceptsOnlySupportedMetricsAndOperators()
    {
        var tools = ProjectAndRenderToolDefinitions.ForLocale();
        var verify = Assert.Single(tools, x => x.Name == "project_brain_verify");
        Assert.True(verify.ReadOnly); Assert.False(verify.Destructive);
        Assert.True(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new { metrics = new { max_far = 5.0 } }), verify.Parameters));
        var record = Assert.Single(tools, x => x.Name == "project_brain_record");
        object Input(string op) => new { projectId = Guid.NewGuid(), expectedRevision = 1, key = "far", kind = "UserRequirement",
            label = "FAR", value = "5", source = "Brief", scope = "project", constraint = new { metric = "max_far", op, threshold = 5 } };
        Assert.True(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(Input("<=")), record.Parameters));
        Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(Input("!=")), record.Parameters));
    }
}
