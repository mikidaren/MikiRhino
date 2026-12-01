using System.Text.Json.Nodes;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class DesignOptionBridgeTests
{
    private static DesignOptionSetPayload Set() => new("set-1", "Design comparison", null, false,
        [Option("A"), Option("B")], "42", "Pending", new("option-A", "option-B", [new("option-A", GfaM2: 0), new("option-B", GfaM2: 100)]));
    private static DesignOptionPayload Option(string code) => new("option-" + code, code, "Option " + code, "Summary", null,
        new(GfaM2: 1000, WwrPct: 40, OpenBimIssues: 1), "GrasshopperParameters", "9", new Dictionary<string, double> { ["height"] = 30 });

    [Fact]
    public void AllOptionRequestsAndEventsRoundTripWithDirectAndMessagePayloads()
    {
        UiToHostRequest[] requests = [new PreviewDesignOptionRequest("set-1", "option-A"), new CommitDesignOptionRequest("set-1", "option-B"), new DiscardDesignOptionsRequest("set-1")];
        foreach (var request in requests) Assert.Equal(request, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("request-1", request)).Request);
        var json = UiBridgeCodec.SerializeEvent("event-1", Set());
        Assert.Contains("\"type\":\"designOptionsUpdated\"", json);
        var decoded = Assert.IsType<DesignOptionSetPayload>(UiBridgeCodec.ParseEvent(json).Event);
        Assert.Equal("42", decoded.DocumentId); Assert.Equal("set-1", decoded.SetId); Assert.Equal(2, decoded.Options.Count);
        Assert.Equal(30, decoded.Options[0].ParameterValues!["height"]);
        var message = new MessageCommittedEvent(new("message-1", "assistant", "", DesignOptions: Set()));
        var restored = Assert.IsType<MessageCommittedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("event-2", message)).Event);
        Assert.Equal("set-1", restored.Message.DesignOptions!.SetId);
    }

    [Theory]
    [InlineData("title", "<div>text stays text</div>", true)]
    [InlineData("setId", "../capability", false)]
    [InlineData("resolution", "Unknown", false)]
    [InlineData("documentId", "0", false)]
    public void ValidatesIdentifiersAndTerminalState(string field, string value, bool valid)
    {
        var envelope = JsonNode.Parse(UiBridgeCodec.SerializeEvent("event", Set()))!; envelope["payload"]![field] = value;
        if (valid) Assert.IsType<DesignOptionSetPayload>(UiBridgeCodec.ParseEvent(envelope.ToJsonString()).Event);
        else Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(envelope.ToJsonString()));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("event", Set() with { IsResolved = true }));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("event", Set() with { IsResolved = true, Resolution = "Committed" }));
    }

    [Fact]
    public void RejectsUnknownFieldsMalformedMetricsImagesAndDuplicateNestedProperties()
    {
        var json = UiBridgeCodec.SerializeEvent("event", Set());
        foreach (var mutate in new Action<JsonNode>[] {
            node => node["payload"]!["apiKey"] = "never accepted", node => node["payload"]!["options"]![0]!["metrics"]!["wwrPct"] = 101,
            node => node["payload"]!["options"]![0]!["thumbnailDataUrl"] = "data:image/png;base64,iVBORw0KGgo=",
            node => node["payload"]!["options"]![0]!["previewObjectIds"] = new JsonArray("a") })
        { var node = JsonNode.Parse(json)!; mutate(node); Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(node.ToJsonString())); }
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(json.Replace("\"height\":30", "\"height\":30,\"height\":31", StringComparison.Ordinal)));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeRequest("r", new CommitDesignOptionRequest("set-1", "constructor")));
    }

    [Fact]
    public void RejectsMissingRequiredStateAndNullDeltaRowsWithoutLeakingParserFailures()
    {
        var missing = JsonNode.Parse(UiBridgeCodec.SerializeEvent("event", Set()))!;
        missing["payload"]!.AsObject().Remove("isResolved");
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(missing.ToJsonString()));
        var nullRow = JsonNode.Parse(UiBridgeCodec.SerializeEvent("event", Set()))!;
        nullRow["payload"]!["comparison"]!["deltas"]![0] = null;
        var failure = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(nullRow.ToJsonString()));
        Assert.Equal("host.bridge.invalid", failure.Data["i18nKey"]);
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("event", Set() with
        { IsResolved = true, Resolution = "Discarded", ActiveOptionId = "option-A" }));
    }
}
