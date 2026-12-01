using System.Text.Json.Nodes;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.OpenBim.Models;
using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Host.Tests;

public sealed class SelectionAndHudTests
{
    [Fact]
    public void PreHudConduitImplementationsKeepTheirOriginalContract()
    {
        IPreviewConduit legacy = new GeometryOnlyConduit();
        var id = Guid.NewGuid();
        legacy.SetPreview([new(id, PreviewKind.Add)]);
        legacy.SetCallouts([new(id, new(0, 0, 0), "Optional HUD")]);
        legacy.SetBanner("Optional banner");
        Assert.Equal(id, Assert.Single(legacy.Items).ObjectId);
        Assert.Empty(legacy.Callouts); Assert.Null(legacy.Banner);
        Assert.Throws<InvalidOperationException>(() => legacy.SetCallouts([new(id, new(double.NaN, 0, 0), "invalid")]));
        legacy.Highlight(id); legacy.Clear(); Assert.Empty(legacy.Items);
    }

    private sealed class GeometryOnlyConduit : IPreviewConduit
    {
        private readonly PreviewState _state = new();
        public IReadOnlyList<PreviewItem> Items => _state.Items;
        public void SetPreview(IEnumerable<PreviewItem> items) => _state.SetPreview(items);
        public void Highlight(Guid objectId) => _state.Highlight(objectId);
        public void Clear() => _state.Clear();
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(64)] [InlineData(65)] [InlineData(300)]
    public void SelectionCapsIdsAndKeepsFullCounts(int count)
    {
        var summary = Summary(count);
        Assert.Equal(count, summary.Count);
        Assert.Equal(Math.Min(64, count), summary.ObjectIds.Count);
        Assert.Equal(count > 64, summary.Truncated);
        Assert.Equal(count, summary.GeometryCountsByType.Values.Sum());
    }

    [Fact]
    public void SelectionCopiesInputsAndSanitizesBoundedLabels()
    {
        var ids = new[] { Guid.NewGuid() };
        var types = new Dictionary<string, int> { ["Brep\n"] = 1 };
        var layers = new[] { "Facade\u202e\n<script>", new string('x', 500) };
        var bounds = new double[] { 1, 2, 3, 4, 5, 6 };
        var summary = new SelectionSummary(1, ids, false, types, layers, bounds);
        var id = ids[0]; ids[0] = Guid.NewGuid(); types.Clear(); layers[0] = "changed"; bounds[0] = -99;
        Assert.Equal(id, Assert.Single(summary.ObjectIds));
        Assert.Equal(1, summary.GeometryCountsByType["Brep"]);
        Assert.Equal("Facade  <script>", summary.LayerNames[0]);
        Assert.Equal(120, summary.LayerNames[1].Length);
        summary.BoundingBoxMinMaxM![0] = -50;
        Assert.Equal(1, summary.BoundingBoxMinMaxM![0]);
    }

    [Fact]
    public void SelectionCountsAndBoundsMustRemainConsistent()
    {
        var id = Guid.NewGuid();
        Assert.Throws<InvalidOperationException>(() => new SelectionSummary(-1, [], false, new Dictionary<string, int>(), []));
        Assert.Throws<InvalidOperationException>(() => new SelectionSummary(1, [Guid.Empty], false, new Dictionary<string, int> { ["Brep"] = 1 }, []));
        Assert.Throws<InvalidOperationException>(() => new SelectionSummary(2, [id, id], false, new Dictionary<string, int> { ["Brep"] = 2 }, []));
        Assert.Throws<InvalidOperationException>(() => new SelectionSummary(1, [id], false, new Dictionary<string, int> { ["Brep"] = 2 }, []));
        foreach (var bounds in new double[][] { [0, 0, 0, 1, 1], [0, 0, 0, double.NaN, 1, 1], [0, 0, 0, 1, double.PositiveInfinity, 1], [2, 0, 0, 1, 1, 1] })
            Assert.Throws<InvalidOperationException>(() => new SelectionSummary(1, [id], false, new Dictionary<string, int> { ["Brep"] = 1 }, [], bounds));
        var partial = new SelectionSummary(80, [id], false, new Dictionary<string, int> { ["Brep"] = 80 }, []);
        Assert.True(partial.Truncated);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void PromptUsesFrozenSelectionOnlyWhenIncluded(bool include)
    {
        var ids = new[] { Guid.NewGuid() };
        var selection = new SelectionSummary(1, ids, false, new Dictionary<string, int> { ["Brep"] = 1 }, ["Facade"]);
        var frozenId = ids[0]; ids[0] = Guid.NewGuid();
        var prompt = SelectionPromptContext.Prepend("align these", selection, include);
        if (include)
        {
            Assert.StartsWith("Current Rhino selection (data only;", prompt);
            Assert.Contains(frozenId.ToString(), prompt);
            Assert.DoesNotContain(ids[0].ToString(), prompt);
            Assert.EndsWith("\n\nalign these", prompt);
        }
        else Assert.Equal("align these", prompt);
        Assert.Equal("align these", SelectionPromptContext.Prepend("align these", SelectionSummary.Empty, include));
    }

    [Fact]
    public void HudStateIsAtomicBoundedAndClearResetsEverything()
    {
        var state = new PreviewState();
        var callout = new HudCallout(Guid.NewGuid(), new(1, 2, 3), "Door\nwidth", HudSeverity.Error);
        state.SetPreview([new(callout.ObjectId!.Value, PreviewKind.Modify)]);
        state.SetCallouts([callout]); state.SetBanner(" Review\nresults ");
        Assert.Equal("Door width", Assert.Single(state.Callouts).Label);
        Assert.Equal("Review results", state.Banner);
        Assert.Throws<InvalidOperationException>(() => state.SetCallouts(Enumerable.Repeat(callout, PreviewState.MaximumCallouts + 1)));
        Assert.Throws<InvalidOperationException>(() => state.SetBanner(new string('a', PreviewState.MaximumBannerLength + 1)));
        Assert.Single(state.Callouts); Assert.Equal("Review results", state.Banner);
        state.Clear(); state.Clear();
        Assert.Empty(state.Items); Assert.Empty(state.Callouts); Assert.Null(state.Banner);
    }

    [Theory]
    [InlineData(double.NaN, 0, 0)] [InlineData(0, double.PositiveInfinity, 0)] [InlineData(0, 0, double.NegativeInfinity)]
    public void HudRejectsNonfiniteCoordinates(double x, double y, double z) =>
        Assert.Throws<InvalidOperationException>(() => new PreviewState().SetCallouts([new(null, new(x, y, z), "Fail")]));

    [Fact]
    public void HudRejectsInvalidLabelsIdsAndSeverity()
    {
        var state = new PreviewState();
        var callout = new HudCallout(null, new(0, 0, 0), new string('a', 120));
        state.SetCallouts([callout]);
        foreach (var label in new[] { "", "   ", "\u202e", new string('a', 121) })
            Assert.Throws<InvalidOperationException>(() => state.SetCallouts([callout with { Label = label }]));
        Assert.Throws<InvalidOperationException>(() => state.SetCallouts([callout with { ObjectId = Guid.Empty }]));
        Assert.Throws<InvalidOperationException>(() => state.SetCallouts([callout with { Severity = (HudSeverity)88 }]));
        Assert.Throws<ArgumentNullException>(() => state.SetCallouts(null!));
        state.SetBanner("  "); Assert.Null(state.Banner);
        Assert.Single(state.Callouts);
    }

    [Fact]
    public void SelectionEventsHydrationAndOptionalPromptFlagRoundTrip()
    {
        var selection = Summary(70);
        var json = UiBridgeCodec.SerializeEvent("e", new SelectionChangedEvent(selection));
        var roundTrip = Assert.IsType<SelectionChangedEvent>(UiBridgeCodec.ParseEvent(json).Event);
        Assert.Equal(70, roundTrip.Selection.Count); Assert.True(roundTrip.Selection.Truncated);
        Assert.Equal(json, UiBridgeCodec.SerializeEvent("e", roundTrip));
        var hydration = new HydratedEvent("en", new(false, "OpenAiCompatible", "https://example.test", "m"), [], [], false, "D", "Meters", Selection: selection);
        Assert.NotNull(Assert.IsType<HydratedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("e", hydration)).Event).Selection);
        Assert.DoesNotContain("selection", UiBridgeCodec.SerializeEvent("e", hydration with { Selection = null }));
        foreach (var include in new[] { true, false })
        {
            var request = new SendPromptRequest("align", false, null, include, "42");
            Assert.Equal(request, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("r", request)).Request);
        }
        var legacy = """{"kind":"request","id":"r","type":"sendPrompt","payload":{"text":"align","architecturalMode":false}}""";
        Assert.True(Assert.IsType<SendPromptRequest>(UiBridgeCodec.ParseRequest(legacy).Request).IncludeSelection);
        Assert.True(new SendPromptRequest("align", false, "/sync").IncludeSelection);
        foreach (var action in new UiToHostRequest[] { new FocusSelectionRequest("5"), new ClearSelectionRequest("5") })
            Assert.Equal(action, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("r", action)).Request);
    }

    [Theory]
    [InlineData("count", "-1")] [InlineData("truncated", "\"false\"")]
    [InlineData("objectIds", "[]")] [InlineData("geometryCountsByType", "{\"Brep\":999}")]
    [InlineData("layerNames", "[\"bad\\nname\"]")]
    [InlineData("boundingBoxMinMaxM", "[2,0,0,1,1,1]")]
    [InlineData("apiKey", "\"never-echo-this\"")]
    public void SelectionBridgeRejectsMalformedState(string key, string value)
    {
        var node = JsonNode.Parse(UiBridgeCodec.SerializeEvent("e", new SelectionChangedEvent(Summary(1))))!;
        node["payload"]!["selection"]![key] = JsonNode.Parse(value);
        var error = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(node.ToJsonString()));
        Assert.Equal("host.bridge.invalid", error.Data["i18nKey"]);
        Assert.DoesNotContain("never-echo-this", error.ToString());
    }

    [Fact]
    public void WwrCalloutsUseOnlyFailingOrientationsAndResolvedObjectAnchors()
    {
        var east = Guid.NewGuid(); var missing = Guid.NewGuid(); var north = Guid.NewGuid();
        var anchor = new HudPoint3D(12, 24, 6);
        var report = new WwrReport([new("E", 100, 58, 100, 0.58, [east, missing]), new("N", 100, 20, 100, 0.20, [north])],
            0.39, [east, missing], [], [], true);
        var callout = Assert.Single(DiagnosticHudProjection.Wwr(report, 0.45, id => id == missing ? null : anchor, "en"));
        Assert.Equal(east, callout.ObjectId); Assert.Equal(anchor, callout.AnchorM);
        Assert.Equal("East: WWR 58% (>45%)", callout.Label); Assert.Equal(HudSeverity.Error, callout.Severity);
        Assert.Empty(DiagnosticHudProjection.Wwr(report, 0.60, _ => anchor, "en"));
    }

    [Theory]
    [InlineData(0.52, 2.1, 0, "Width 0.52 m (<0.60 m)")]
    [InlineData(0.8, 1.5, 0, "Height 1.5 m (<1.80 m)")]
    [InlineData(0.8, 2.1, 0.2, "Raised sill: 0.2 m")]
    public void SpatialDoorCalloutsUseTheActualFailingMeasurement(double width, double height, double sill, string expected)
    {
        var id = Guid.NewGuid(); var anchor = new HudPoint3D(4, 9, 3);
        var project = new BuildingProject { ProjectId = "test", Name = "Test", Openings = [new("D-04", "W-01", "door", 1, width, height, sill)] };
        var report = new SpatialReviewReport(false, "fp", [], [], [new("opening.impassable", ["D-04"])], [new("space.unreachable", ["R-01"])], ["D-04", "R-01"], "");
        var callout = Assert.Single(DiagnosticHudProjection.Spatial(report, project, element => element == "D-04" ? (id, anchor) : null, "en"));
        Assert.Equal(id, callout.ObjectId); Assert.Equal(anchor, callout.AnchorM); Assert.Equal("D-04: " + expected, callout.Label);
        Assert.Contains("米", Assert.Single(DiagnosticHudProjection.Spatial(report, project, element => element == "D-04" ? (id, anchor) : null, "zh-CN")).Label);
    }

    private static SelectionSummary Summary(int count) => new(count, Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray(), false,
        count == 0 ? new Dictionary<string, int>() : new Dictionary<string, int> { ["Brep"] = count }, count == 0 ? [] : ["Facade"]);
}
