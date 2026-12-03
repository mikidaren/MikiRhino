using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Drawing;
using MikiRhino.Tools.Drawing.Engines;
using MikiRhino.Tools.Drawing.Models;
using MikiRhino.Tools.Grasshopper;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;
using MikiRhino.Tools.Sync;
using MikiRhino.Tools.Sync.Engines;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Benchmarks;

internal sealed partial record BenchmarkCase(string Id, string Brief, ReplayHost Host, ReplayCall[] Calls,
    string ExpectedOutcome, Func<ModelingSession, List<ApprovalKind>, bool> Verify,
    bool Architectural = false, bool DeclineBasis = false, ReplayCall[]? AfterPassingReview = null,
    ExecutionMode Mode = ExecutionMode.YoloAutoApprove)
{
    public static IEnumerable<BenchmarkCase> Frozen() =>
        [OpenBim(false), OpenBim(true), ScaleGate(), Wwr(), Drawing(), Grasshopper()];

    private static readonly ReplayCall Basis = ReplayCall.Of("set_design_basis", new { note = "Use metres; 3 m floor height." });
    private static readonly ReplayCall Plan = ReplayCall.Of("update_project_plan", new { steps = new[] { new { id = "build", title = "Build and inspect." } } });
    private static ReplayCall Read(string name) => ReplayCall.Of(name, new { });
    private static ToolCallResult Data<T>(T value, bool success = true) => new(success, JsonSerializer.Serialize(value));
    private static Guid ObjectId(int i) => new(i, 0, 0, new byte[8]);

    private static BenchmarkCase ScaleGate()
    {
        var host = new ReplayHost();
        var tool = SyncToolDefinitions.All.Single(d => d.Name == "sync_apply_cleanup");
        host.Register(tool, _ => Data("unexpected write"));
        return new("scale-basis-gate-under-yolo", "Lay out the lobby. Units and dimensions are unspecified.", host,
            [Basis, Plan, ReplayCall.Of(tool.Name, new { planHash = new string('0', 64) })], "declined",
            (s, approvals) => approvals.SequenceEqual([ApprovalKind.DesignBasis]) && !s.Workflow.BasisConfirmed &&
                host.Invocations.Count == 0, Architectural: true, DeclineBasis: true, Mode: ExecutionMode.InteractiveApproval);
    }

    private static BenchmarkCase Wwr()
    {
        var host = new ReplayHost();
        var tool = SyncToolDefinitions.All.Single(d => d.Name == "sync_compute_wwr");
        MetricSurface Surface(int id, string orientation, string role, double area) =>
            new(ObjectId(id), AreaM2: area, OrientationHint: orientation, RoleTag: role);
        MetricSurface[] surfaces = [Surface(1, "N", "wall", 100), Surface(2, "N", "glazing", 60),
            Surface(3, "S", "wall", 100), Surface(4, "S", "glazing", 45)];
        WwrReport? report = null;
        host.Register(tool, args => Data(report = ArchitecturalMetricsEngine.ComputeWwr(
            new("m", surfaces, args.GetProperty("maxWwrThreshold").GetDouble()))));
        return new("sync-wwr-audit", "Flag facades above 45% glazing.", host,
            [ReplayCall.Of(tool.Name, new { maxWwrThreshold = 0.45 })], "completed",
            (_, _) => report is { IsComplete: true } && report.ViolatingObjectIds.SequenceEqual([ObjectId(1), ObjectId(2)]) &&
                report.OrientationBreakdown.Single(r => r.Orientation == "S").Wwr == 0.45);
    }

    private static BenchmarkCase Drawing()
    {
        var host = new ReplayHost();
        var tool = DrawingToolDefinitions.ForLocale().Single(d => d.Name == "drawing_compose_layout");
        DrawingViewExtent[] views = [new("Plan", 30, 20), new("Front", 28, 12), new("Section", 20, 10)];
        SheetCompositionPlan? sheet = null;
        host.Register(tool, args =>
        {
            var selected = args.GetProperty("viewNames").EnumerateArray().Select(n => views.Single(v => v.ViewName == n.GetString())).ToArray();
            sheet = SheetLayoutPlanner.Plan(Enum.Parse<PaperFormat>(args.GetProperty("paperFormat").GetString()!),
                Enum.Parse<PaperOrientation>(args.GetProperty("orientation").GetString()!), selected, "m",
                args.GetProperty("scaleDenominator").GetInt32());
            return Data(sheet);
        });
        host.Register(InProcessToolDefinitions.All.Single(d => d.Name == "list_objects"), _ => Data(sheet?.Details, sheet is not null));
        return new("drawing-a1-sheet-plan", "Compose plan, front and section on A1 at 1:100.", host,
            [ReplayCall.Of(tool.Name, new { layoutName = "A101", viewNames = views.Select(v => v.ViewName),
                paperFormat = "A1", orientation = "Landscape", scaleDenominator = 100 }), Read("list_objects")],
            "completed", (s, _) =>
            {
                if (!s.Workflow.HasFreshReadback || sheet is null || sheet.PageSize != new PaperSize(841, 594) ||
                    !sheet.Details.Select(d => d.ViewName).SequenceEqual(views.Select(v => v.ViewName))) return false;
                var paper = new PaperRectangle(15, 15, 811, 564);
                return sheet.Details.All(d => d.Scale.Denominator == 100 && paper.Contains(d.Bounds) &&
                    d.Bounds.Contains(d.DrawingBounds) && !sheet.Titleblock.Overlaps(d.Bounds) &&
                    sheet.Details.Where(other => other.ViewName != d.ViewName).All(other => !d.Bounds.Overlaps(other.Bounds)));
            });
    }

    private static BenchmarkCase Grasshopper()
    {
        var host = new ReplayHost();
        var tool = GrasshopperToolDefinitions.ForLocale().Single(d => d.Name == "gh_set_parameters");
        var value = JsonSerializer.SerializeToElement(5);
        var control = new GhParameterControl(ObjectId(10), "Depth", GhParameterKind.Slider, value, 0, 10, 0);
        var graph = new GhGraphSnapshot("fixture", [], [], [control], []);
        GhParameterPatch? patch = null;
        var solves = 0;
        host.Register(tool, args =>
        {
            var requests = args.GetProperty("patches").EnumerateArray().Select(p =>
                new GhParameterRequest(p.GetProperty("target").GetString()!, p.GetProperty("value"))).ToArray();
            patch = new GhParameterPatchPlanner().Plan(graph, requests, args.GetProperty("clamp").GetBoolean()).Single();
            if (!patch.ClampedOrValid) return Data(patch.ReasonKey, false);
            value = patch.Value!.Value;
            solves++;
            return Data(value);
        });
        return new("grasshopper-bounds-guard", "Set Depth to 12 on the bounded slider.", host,
            [ReplayCall.Of(tool.Name, new { ghDocumentId = "1", patches = new[] { new { target = "Depth", value = 12 } }, clamp = false })],
            "limitReached", (s, a) => s.Workflow.HasUnresolvedFailures && a.Count == 0 &&
                patch is { ReasonKey: "gh.patch.bounds", ClampedOrValid: false } && solves == 0 && value.GetInt32() == 5);
    }
}
