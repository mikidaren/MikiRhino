using System.Text.Json;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhWorkbenchProjectionTests
{
    private static readonly Guid Input = Guid.Parse("3c7a1b3c-8528-451e-a003-afed07f84d5a");
    private static readonly Guid Output = Guid.Parse("3c7a1b3c-8528-451e-a003-afed07f84d5b");
    [Fact]
    public void ProjectsActualWiresHealthTimesAndGroupsWithoutInventingMetrics()
    {
        var state = GhWorkbenchProjection.Create(Graph(), "17", Card(), bakeTargets: [Output.ToString("D")]);
        Assert.Equal(5, state.Stages.Count);
        Assert.Equal(2, state.Nodes.Count); Assert.Single(state.Wires);
        Assert.Equal(Input.ToString("D"), Assert.Single(state.Nodes[1].UpstreamGuids));
        Assert.Equal("Graft", state.Wires[0].TreeModifier);
        Assert.Equal(62, state.Metrics!.SolveTotalMs); Assert.Equal(1, state.Metrics.ErrorCount);
        Assert.Null(state.Metrics.GfaM2); Assert.Null(state.Metrics.WwrPct);
        Assert.Single(state.GroupedControls); Assert.Single(state.GroupedControls[0].Controls);
        Assert.Equal(Card().CardId, state.ControlsCard!.CardId);
    }
    [Fact]
    public void ScrubsAllDisplayedStringsAndKeepsUpstreamEvidenceInLocalizedRepairPrompt()
    {
        const string key = "sk-workbench-secret-123456789";
        const string known = "privateCredentialNoPattern";
        var graph = Graph() with { DocumentName = key, Components = Graph().Components.Select(node => node with
            { Name = known, NickName = key, OutputTreeBadges = ["{0} × 24", "Bearer secret-value"] }).ToArray(),
            Diagnostics = [new(Output, GhDiagnosticLevel.Error, "API_KEY='" + key + "'")] };
        var state = GhWorkbenchProjection.Create(graph, "17", Card() with { Title = key,
            Controls = Card().Controls.Select(control => control with { Label = known }).ToArray() }, secrets: [known]);
        var json = UiBridgeCodec.SerializeEvent("state", new GhWorkbenchUpdatedEvent(state));
        Assert.DoesNotContain(key, json); Assert.DoesNotContain(known, json);
        var prompt = GhWorkbenchProjection.RepairPrompt(state, Output.ToString("D"), "zh-CN");
        Assert.Contains("诊断", prompt); Assert.Contains("gh_patch_graph", prompt); Assert.Contains(Input.ToString("D"), prompt);
        Assert.DoesNotContain(key, prompt); Assert.DoesNotContain(known, prompt);
    }
    [Fact]
    public void RejectsStaleCardAndUnknownNodeAndDropsInvalidNumericMetrics()
    {
        Assert.Throws<InvalidOperationException>(() => GhWorkbenchProjection.Create(Graph(), "17", Card() with { DocumentId = "18" }));
        var state = GhWorkbenchProjection.Create(Graph(), "17", gfaM2: double.NaN, wwrPct: 101);
        Assert.Null(state.Metrics!.GfaM2); Assert.Null(state.Metrics.WwrPct);
        Assert.Throws<InvalidOperationException>(() => GhWorkbenchProjection.RepairPrompt(state, Guid.NewGuid().ToString("D")));
    }
    [Fact]
    public void UngroupedManualGraphGetsFiniteFallbackCoordinatesAndSafeMetricValues()
    {
        var graph = Graph() with { Components = Graph().Components.Select(node => node with { StageId = null, X = null, Y = null }).ToArray() };
        var state = GhWorkbenchProjection.Create(graph, "17", gfaM2: 1800, wwrPct: 40);
        Assert.Contains(state.Stages, stage => stage.Id == "unassigned");
        Assert.All(state.Nodes, node => { Assert.True(double.IsFinite(node.X)); Assert.True(double.IsFinite(node.Y)); });
        Assert.Equal(1800, state.Metrics!.GfaM2); Assert.Equal(40, state.Metrics.WwrPct);
    }
    [Fact]
    public void SpatialHudUsesTheEvaluatedMetricsAndLocalizedPreviewStatus()
    {
        var state = GhWorkbenchProjection.Create(Graph(), "17", gfaM2: 1800.5, wwrPct: 35);
        var banner = GhWorkbenchProjection.PreviewBanner(state, "zh-CN");
        Assert.Contains("参数预览", banner); Assert.Contains("GFA 1800.5 m²", banner); Assert.Contains("WWR 35%", banner);
        Assert.Contains("62 ms", banner); Assert.InRange(banner.Length, 1, 160);
    }
    [Fact]
    public void MetricsUseTheActualPythonOutputAndRejectAmbiguousData()
    {
        Assert.Equal(1800, GhWorkbenchProjection.SingleScalarMetric([("out", 999), ("a", 1800)]));
        Assert.Null(GhWorkbenchProjection.SingleScalarMetric([("out", 999)]));
        Assert.Null(GhWorkbenchProjection.SingleScalarMetric([("a", 1800), ("b", 2000)]));
        Assert.Null(GhWorkbenchProjection.SingleScalarMetric([("a", double.NaN)]));
    }
    [Fact]
    public void ClearNeverRelabelsCandidateTelemetryAsCommittedAndStaleSnapshotsCannotAct()
    {
        var state = GhWorkbenchProjection.Create(Graph(), "17", Card());
        GhWorkbenchProjection.RequireCurrent(state, "17", "1234", "revision", "revision", requireCommitted: true);
        Assert.Throws<InvalidOperationException>(() => GhWorkbenchProjection.RequireCurrent(state, "17", "1234", "revision", "changed", true));
        var candidate = state with { PreviewOnly = true };
        Assert.Throws<InvalidOperationException>(() => GhWorkbenchProjection.RequireCurrent(candidate, "17", "1234", "revision", "revision", true));
        var cleared = candidate.WithoutInteractions("17");
        Assert.False(cleared.Available); Assert.Empty(cleared.Nodes); Assert.Null(cleared.Metrics); Assert.Null(cleared.ControlsCard);
        Assert.Throws<InvalidOperationException>(() => GhWorkbenchProjection.RequireCurrent(cleared, "17", "1234", "revision", "revision", true));
        var committed = state.WithoutInteractions("17");
        Assert.True(committed.Available); Assert.Null(committed.ControlsCard); Assert.Empty(committed.GroupedControls);
        Assert.False(state.WithoutInteractions("18").Available);
    }
    private static GhGraphSnapshot Graph() => new("Tower",
        [new(Input, GhxGraphParser.SliderType, "Number Slider", "Height", StageId: "01_inputs", SolveTimeMs: 2, OutputTreeBadges: ["{0} × 1"]),
         new(Output, Guid.NewGuid(), "Loft", "Form", StageId: "02_massing", SolveTimeMs: 60, Health: GhComponentHealth.Error,
             UpstreamNodeIds: ["recipe_input_id"])],
        [new(Input, Guid.NewGuid(), Input, Output, GhTreeModifier.Graft)],
        [new(Input, "Height", GhParameterKind.Slider, JsonSerializer.SerializeToElement(5), 1, 10, 0)],
        [new(Output, GhDiagnosticLevel.Error, "Check input list")], RuntimeId: "1234", RuntimeDiagnosticsAvailable: true);
    private static ParameterControlsEvent Card() => new("card", "Tower", "Grasshopper", "1234", [new(Input.ToString("D"), "Height", 1, 10, 1, 5)], "17");
}
