using System.Text.Json;
using System.Text.Json.Nodes;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class UiBridgeSerializationTests
{
    public static TheoryData<UiToHostRequest, string> Requests => new()
    {
        { new ReadyRequest(), "ready" }, { new SendPromptRequest("hello", true, "/sync"), "sendPrompt" },
        { new StopRunRequest(), "stopRun" }, { new NewChatRequest(), "newChat" },
        { new SetExecutionModeRequest(true), "setExecutionMode" },
        { new ResolveApprovalRequest("a", true, "preview"), "resolveApproval" },
        { new FocusObjectRequest(Guid.NewGuid().ToString()), "focusObject" },
        { new PreviewDiffRequest(true), "previewDiff" },
        { new SaveSettingsRequest("OpenAiCompatible", "https://example.com/v1", "m", "en", "secret-fixture"), "saveSettings" },
        { new RefreshModelsRequest(), "refreshModels" }
    };
    public static TheoryData<HostToUiEvent, string> Events => new()
    {
        { Hydrated(), "hydrated" }, { new StreamDeltaEvent("m", "text"), "streamDelta" },
        { new MessageCommittedEvent(new BridgeChatMessage("m", "assistant", "text", false, [new BridgePlanStep("p", "Plan", "done")])), "messageCommitted" },
        { new ToolActivityEvent("t", "list_objects", "done", "Read"), "toolActivity" },
        { new ApprovalRequestedEvent("a", "DesignBasis", "Basis", "Approve", true), "approvalRequested" },
        { new DiffUpdatedEvent([new BridgeDiffItem(Guid.NewGuid().ToString(), "Object")], [], []), "diffUpdated" },
        { new MetricsUpdatedEvent(null, 4, null, 1, 2, 21.5), "metricsUpdated" },
        { new RunStateChangedEvent(false, "completed"), "runStateChanged" }
    };

    [Theory, MemberData(nameof(Requests))]
    public void EveryRequestRoundTrips(UiToHostRequest request, string type)
    {
        var json = UiBridgeCodec.SerializeRequest("req-1", request);
        var parsed = UiBridgeCodec.ParseRequest(json);
        Assert.Equal("req-1", parsed.Id);
        Assert.Equal(request.GetType(), parsed.Request.GetType());
        Assert.Equal(json, UiBridgeCodec.SerializeRequest(parsed.Id, parsed.Request));
        using var document = JsonDocument.Parse(json);
        Assert.Equal("request", document.RootElement.GetProperty("kind").GetString());
        Assert.Equal(type, document.RootElement.GetProperty("type").GetString());
    }

    [Theory, MemberData(nameof(Events))]
    public void EveryEventRoundTrips(HostToUiEvent message, string type)
    {
        var json = UiBridgeCodec.SerializeEvent("evt-1", message);
        var parsed = UiBridgeCodec.ParseEvent(json);
        Assert.Equal("evt-1", parsed.Id);
        Assert.Equal(message.GetType(), parsed.Event.GetType());
        Assert.Equal(json, UiBridgeCodec.SerializeEvent(parsed.Id, parsed.Event));
        using var document = JsonDocument.Parse(json);
        Assert.Equal("event", document.RootElement.GetProperty("kind").GetString());
        Assert.Equal(type, document.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public void HydratedCannotCarrySecretsAndRequestDiagnosticsRedactThem()
    {
        var json = UiBridgeCodec.SerializeEvent("e", Hydrated());
        using var document = JsonDocument.Parse(json);
        Assert.False(HasSecretField(document.RootElement));
        var request = new SaveSettingsRequest("OpenAiCompatible", "https://example.com", "m", "en", "sensitive-key");
        Assert.DoesNotContain("sensitive-key", request.ToString());
        var requestJson = UiBridgeCodec.SerializeRequest("s", request);
        Assert.Contains("sensitive-key", requestJson);
        using var requestDocument = JsonDocument.Parse(requestJson);
        var envelope = new UiBridgeEnvelope("request", "s", "saveSettings", requestDocument.RootElement.GetProperty("payload").Clone());
        Assert.DoesNotContain("sensitive-key", envelope.ToString());
        var node = JsonNode.Parse(json)!;
        node["payload"]!["settingsSummary"]!["apiKey"] = "sensitive-key";
        var invalid = node.ToJsonString();
        var error = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(invalid));
        Assert.DoesNotContain("sensitive-key", error.ToString());
        Assert.Equal("host.bridge.invalid", error.Data["i18nKey"]);
    }

    [Fact]
    public void UnknownUsageRemainsNullWhileOptionalFieldsAreOmitted()
    {
        using var metrics = JsonDocument.Parse(UiBridgeCodec.SerializeEvent("e", new MetricsUpdatedEvent(null, null, null, 0, 2, 0)));
        foreach (var key in new[] { "inputTokens", "outputTokens", "cachedInputTokens" })
            Assert.Equal(JsonValueKind.Null, metrics.RootElement.GetProperty("payload").GetProperty(key).ValueKind);
        var run = UiBridgeCodec.SerializeEvent("e", new RunStateChangedEvent(false));
        Assert.DoesNotContain("outcome", run);
        var request = UiBridgeCodec.SerializeRequest("r", new SaveSettingsRequest("Gemini", "https://example.com", "m", "zh-CN"));
        Assert.DoesNotContain("apiKey", request);
    }

    [Theory]
    [InlineData("""{"kind":"event","id":"x","type":"ready","payload":{}}""")]
    [InlineData("""{"kind":"request","id":"x","type":"unknown","payload":{}}""")]
    [InlineData("""{"kind":"request","id":"x","type":"ready","payload":{"apiKey":"sensitive-key"}}""")]
    [InlineData("""{"kind":"request","id":"x","type":"sendPrompt","payload":{"text":"a"}}""")]
    [InlineData("""{"kind":"request","id":"x","type":"setExecutionMode","payload":{"yolo":"true"}}""")]
    [InlineData("""{"kind":"request","id":"x","type":"ready","type":"newChat","payload":{}}""")]
    [InlineData("""{"kind":"request","id":"","type":"ready","payload":{}}""")]
    [InlineData("""{"kind":"request","id":"x","type":"resolveApproval","payload":{"approvalId":"a","approved":true,"mode":"auto"}}""")]
    public void MalformedOrConfusedRequestsFailWithoutPayloadEcho(string json)
    {
        var error = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(json));
        Assert.DoesNotContain("sensitive-key", error.ToString());
        Assert.Equal("host.bridge.invalid", error.Data["i18nKey"]);
    }

    [Fact]
    public void ProtectedApprovalCannotBeSerializedAsBypassable()
    {
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("e", new ApprovalRequestedEvent("a", "EndpointSwitch", "Switch", "Confirm", false)));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("e", new MetricsUpdatedEvent(-1, null, null, 0, 0, 0)));
        var error = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("e", new MetricsUpdatedEvent(null, null, null, 0, 0, double.NaN)));
        Assert.Equal("host.bridge.invalid", error.Data["i18nKey"]);
    }

    private static HydratedEvent Hydrated() => new("en", new SettingsSummary(true, "OpenAiCompatible", "https://example.com/v1", "m"),
        [new BridgeModelDescriptor("m", "Model", "OpenAiCompatible")],
        [new BridgeSkillMetadata("cad-sync", "/sync", "Sync", "同步", "Inspect", "检查")], false, "Document", "Millimeters");

    private static bool HasSecretField(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.Object => item.EnumerateObject().Any(p => p.Name.Equals("apiKey", StringComparison.OrdinalIgnoreCase) || HasSecretField(p.Value)),
        JsonValueKind.Array => item.EnumerateArray().Any(HasSecretField),
        _ => false
    };
}
