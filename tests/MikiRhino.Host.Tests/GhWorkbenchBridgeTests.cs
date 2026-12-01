using System.Text.Json;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class GhWorkbenchBridgeTests
{
    private const string Node = "3c7a1b3c-8528-451e-a003-afed07f84d5a";
    public static IEnumerable<object[]> Requests()
    {
        yield return [new GhInspectWorkbenchRequest("17", "1234")];
        yield return [new GhInspectWorkbenchRequest()];
        yield return [new GhTidyCanvasRequest("1234", true, false)];
        yield return [new GhDiagnoseNodeRequest("1234", Node)];
        yield return [new GhBakeOutputsRequest("1234", "Architecture::Tower", [Node])];
        yield return [new GhSaveAsSkillRequest("1234", "tower-one", "Tower", "高层", "A parametric tower")];
    }
    [Theory, MemberData(nameof(Requests))]
    public void RequestsRoundTrip(UiToHostRequest request)
    {
        var serialized = UiBridgeCodec.SerializeRequest("request", request);
        var parsed = UiBridgeCodec.ParseRequest(serialized);
        Assert.Equal("request", parsed.Id);
        Assert.Equal(serialized, UiBridgeCodec.SerializeRequest(parsed.Id, parsed.Request));
    }
    [Fact]
    public void EventsRoundTripWithStageControlsAndTelemetry()
    {
        HostToUiEvent[] events = [new GhWorkbenchUpdatedEvent(State()), new GhWorkbenchUpdatedEvent(GhWorkbenchState.Unavailable("0")),
            new GhTidyRejectedEvent("1234"), new GhTidyRejectedEvent("1234", "Grasshopper 有可重做的编辑。"),
            new GhCanvasExplainedEvent("1234", false, "<script>", 3, 1, 5),
            new GhSkillSavedEvent(true, "tower-one", "/project/.miki-rhino/skills/tower-one/SKILL.md", "Saved"),
            new GhSkillSavedEvent(false, null, null, "Choose another slug")];
        foreach (var message in events)
        {
            var serialized = UiBridgeCodec.SerializeEvent("event", message);
            var parsed = UiBridgeCodec.ParseEvent(serialized);
            Assert.Equal(serialized, UiBridgeCodec.SerializeEvent(parsed.Id, parsed.Event));
        }
    }
    [Theory]
    [InlineData("../escape")][InlineData("UPPER")][InlineData("")][InlineData("a")][InlineData("CON")]
    [InlineData("con")][InlineData("builtin")][InlineData("examples")][InlineData("system")]
    [InlineData("C:\\escape")][InlineData("/root")][InlineData("tower\n")]
    public void CodecRejectsUnsafeSlug(string slug) => Assert.Throws<InvalidOperationException>(() =>
        UiBridgeCodec.SerializeRequest("id", new GhSaveAsSkillRequest("1", slug, "Name", null, "Description")));

    [Theory]
    [InlineData("0")][InlineData("01")][InlineData("-1")][InlineData("one")][InlineData("18446744073709551616")]
    public void RuntimeIdentityIsCanonicalPositiveUlong(string id) => Assert.Throws<InvalidOperationException>(() =>
        UiBridgeCodec.SerializeRequest("id", new GhDiagnoseNodeRequest(id, Node)));

    [Theory]
    [InlineData("not-a-guid")][InlineData("00000000-0000-0000-0000-000000000000")]
    public void CodecRejectsInvalidNode(string node) => Assert.Throws<InvalidOperationException>(() =>
        UiBridgeCodec.SerializeRequest("id", new GhDiagnoseNodeRequest("1", node)));

    [Fact]
    public void CodecRejectsDuplicateFieldsUnknownFieldsAndRepeatedBakeTargets()
    {
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest("""
            {"kind":"request","id":"id","type":"ghInspectWorkbench","payload":{"documentId":"1","documentId":"2"}}
            """));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest("""
            {"kind":"request","id":"id","type":"ghInspectWorkbench","payload":{"apiKey":"secret"}}
            """));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("id", new GhBakeOutputsRequest("1", NodeGuids: [Node, Node])));
    }
    [Fact]
    public void TidyRequiresExactFieldsAndBoundedUtf8Summary()
    {
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest("""
            {"kind":"request","id":"id","type":"ghTidyCanvas","payload":{"ghDocumentId":"17","applyLayout":"true","renameGenericSliders":true}}
            """));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhCanvasExplainedEvent("17", true, new string('界', 6000), 1, 1, 5)));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhCanvasExplainedEvent("17", true, "summary", 1, 2, 5)));
    }

    [Fact]
    public void ControlsMustBeIssuedForTheSameDocumentAndEntireGroupedSchema()
    {
        var state = State();
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhWorkbenchUpdatedEvent(state with
            { ControlsCard = state.ControlsCard! with { DocumentId = "18" } })));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhWorkbenchUpdatedEvent(state with
            { GroupedControls = [new("01_inputs", "Inputs", [])] })));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhWorkbenchUpdatedEvent(state with
            { ControlsCard = null })));
    }
    [Fact]
    public void GraphRejectsDanglingWiresNodesAndNonfiniteCoordinates()
    {
        var state = State();
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhWorkbenchUpdatedEvent(state with
            { Wires = [new(Node, Guid.NewGuid().ToString("D"))] })));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhWorkbenchUpdatedEvent(state with
            { Nodes = [state.Nodes[0] with { X = double.NaN }] })));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("id", new GhWorkbenchUpdatedEvent(state with
            { Nodes = [state.Nodes[0] with { StageId = "missing" }] })));
    }
    [Fact]
    public void ToggleCapabilitiesAcceptOnlyDiscreteZeroOrOne()
    {
        var registry = new ParameterCardRegistry();
        var controls = new[] { new ParameterControlItem(Node, "Enable", 0, 1, 1, 0, Kind: "toggle") };
        var issued = registry.Issue(17, "revision", "Controls", "Grasshopper", "1234", controls);
        Assert.Equal(issued, registry.Require(new(issued.CardId, issued.TargetKind, issued.TargetId, new Dictionary<string, double> { [Node] = 1 }, false), 17, "revision"));
        Assert.Throws<InvalidOperationException>(() => registry.Require(new(issued.CardId, issued.TargetKind, issued.TargetId, new Dictionary<string, double> { [Node] = .5 }, true), 17, "revision"));
        Assert.False(ParameterCardRegistry.ValidControls([controls[0] with { Step = .5 }]));
        Assert.False(ParameterCardRegistry.ValidControls([controls[0] with { Kind = "executable" }]));
    }
    private static GhWorkbenchState State()
    {
        var control = new ParameterControlItem(Node, "Height", 1, 10, 1, 5, "m");
        var card = new ParameterControlsEvent("card", "Tower", "Grasshopper", "1234", [control], "17");
        return new(true, "1234", "Tower", [new("01_inputs", "Inputs", "#123abc")],
            [new(Node, "Slider", "Height", "01_inputs", 0, 0, "warning", 51, ["{0} × 1"], "Check height", [])], [],
            [new("01_inputs", "Inputs", [control])], new(null, null, 51, 0, 1), [Node], "17", card);
    }
}
