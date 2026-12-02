using System.Text.Json;
using MikiRhino.Core.Configuration;
using System.Text.Json.Serialization;
using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record UiBridgeEnvelope(string Kind, string Id, string Type, JsonElement Payload)
{
    public override string ToString() => nameof(UiBridgeEnvelope) + " { Payload = [REDACTED] }";
}

public abstract record UiToHostRequest;
public sealed record ReadyRequest : UiToHostRequest;
public sealed record SendPromptRequest(string Text, bool ArchitecturalMode, string? SlashCommand = null, bool IncludeSelection = true, string? DocumentId = null,
    string? AnnotatedViewportImage = null, string? MarkupNote = null, string? CameraSummary = null, string? MarkupCaptureId = null,
    bool ParametricMode = false) : UiToHostRequest
{
    public override string ToString() => nameof(SendPromptRequest) + " { Content = [REDACTED] }";
}
public sealed record StopRunRequest : UiToHostRequest;
public sealed record NewChatRequest : UiToHostRequest;
public sealed record SetExecutionModeRequest(bool Yolo) : UiToHostRequest;
public sealed record SetThemePreferenceRequest(string Theme) : UiToHostRequest;
public sealed record ResolveApprovalRequest(string ApprovalId, bool Approved, string? Mode = null) : UiToHostRequest;
public sealed record FocusObjectRequest(string ObjectId) : UiToHostRequest;
public sealed record FocusSelectionRequest(string DocumentId) : UiToHostRequest;
public sealed record ClearSelectionRequest(string DocumentId) : UiToHostRequest;
public sealed record PreviewDiffRequest(bool Enabled) : UiToHostRequest;
public sealed record SaveSettingsRequest(string ProviderKind, string BaseUrl, string ModelId, string Locale, string? ApiKey = null, bool? AutoStartMcpBridge = null, string? Theme = null,
    bool? ShowDeveloperDetails = null, bool? ArchitecturalMode = null) : UiToHostRequest
{
    public override string ToString() => nameof(SaveSettingsRequest) + " { ApiKey = [REDACTED] }";
}
public sealed record RefreshModelsRequest : UiToHostRequest;
public sealed record UndoLastTurnRequest : UiToHostRequest;
public sealed record ReloadSkillsRequest : UiToHostRequest;
public sealed record CaptureForMarkupRequest(int? Width = null, int? Height = null, string? DocumentId = null) : UiToHostRequest;
public sealed record SpatialInteractionsClearedEvent(string DocumentId) : HostToUiEvent;
public sealed record MarkupCapturedEvent(string ViewportName, string CameraSummary, string ImageDataUrl,
    string? CaptureId = null, string? DocumentId = null) : HostToUiEvent
{
    public override string ToString() => nameof(MarkupCapturedEvent) + " { Image = [REDACTED] }";
}

public sealed record SettingsSummary(bool HasApiKey, string ProviderKind, string BaseUrl, string ModelId, string? MaskedKeyHint = null, bool AutoStartMcpBridge = false,
    [property: JsonPropertyName("oauthProfile")] OAuthProfileSummary? OAuthProfile = null,
    [property: JsonPropertyName("oauthStatus")] OAuthStatusSummary? OAuthStatus = null, bool? MagpieFollowing = null,
    bool? ShowDeveloperDetails = null, bool? ArchitecturalMode = null);
public sealed record BridgeModelDescriptor(string Id, string DisplayName, string ProviderKind, string? Group = null, string? Strategy = null);
public sealed record BridgeSkillMetadata(string Id, string SlashCommand, string Name, string NameZh, string Description, string DescriptionZh,
    string Scope = "BuiltIn", string Category = "general", bool Enabled = true, bool AlwaysOn = false);
public sealed record BridgePlanStep(string Id, string Title, string Status);
public sealed record BridgeChatMessage(string Id, string Role, string Text, bool? IsError = null, IReadOnlyList<BridgePlanStep>? Plan = null, string? ViewportImage = null, ParameterControlsEvent? ParameterControls = null, DesignOptionSetPayload? DesignOptions = null);
public sealed record BridgeSessionSummary(string Role, string Text);
public sealed record BridgeDiffItem(string ObjectId, string Label);

public abstract record HostToUiEvent;
public sealed record HydratedEvent(string Locale, SettingsSummary SettingsSummary, IReadOnlyList<BridgeModelDescriptor> Models,
    IReadOnlyList<BridgeSkillMetadata> Skills, bool Yolo, string DocumentName, string Units, bool CanUndoLastTurn = false, string DocumentId = "",
    IReadOnlyList<BridgeSessionSummary>? SessionSummary = null, SelectionSummary? Selection = null,
    IReadOnlyList<DesignConstraint>? Constraints = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ConstraintsUnavailable = false, McpBridgeStatus? McpBridge = null,
    string? Theme = null) : HostToUiEvent;
public sealed record SelectionChangedEvent(SelectionSummary Selection) : HostToUiEvent;
public sealed record StreamDeltaEvent(string MessageId, string TextDelta) : HostToUiEvent;
public sealed record MessageCommittedEvent(BridgeChatMessage Message) : HostToUiEvent;
public sealed record ToolActivityEvent(string ToolCallId, string Name, string Status, string Summary, string? ViewportImage = null) : HostToUiEvent;
public sealed record ApprovalRequestedEvent(string ApprovalId, string Kind, string Title, string Description, bool NonBypassable) : HostToUiEvent;
public sealed record DiffUpdatedEvent(IReadOnlyList<BridgeDiffItem> Created, IReadOnlyList<BridgeDiffItem> Modified, IReadOnlyList<BridgeDiffItem> Deleted) : HostToUiEvent;
public sealed record MetricsUpdatedEvent(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? InputTokens,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? OutputTokens,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.Never)] long? CachedInputTokens,
    int CallsWithUsage, int CallsWithoutUsage, double WallTimeMs) : HostToUiEvent;
public sealed record RunStateChangedEvent(bool Busy, string? Outcome = null, bool CanUndoLastTurn = false) : HostToUiEvent;

/// <summary>Closed protocol. No arbitrary object, extension-data or secret-bearing settings type can be serialized as an event.</summary>
public static partial class UiBridgeCodec
{
    private const int MaximumMessageCharacters = 12 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 32
    };
    private static readonly IReadOnlyDictionary<string, Type> Requests = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["openExternalUrl"] = typeof(OpenExternalUrlRequest), ["followMagpie"] = typeof(FollowMagpieRequest),
        ["saveOAuthProfile"] = typeof(SaveOAuthProfileRequest), ["oauthLogin"] = typeof(OAuthLoginRequest), ["oauthLogout"] = typeof(OAuthLogoutRequest),
        ["discardTestCredential"] = typeof(DiscardTestCredentialRequest),
        ["setSkillEnabled"] = typeof(SetSkillEnabledRequest),
        ["testConnection"] = typeof(TestConnectionRequest), ["updateConstraints"] = typeof(UpdateConstraintsRequest),
        ["previewDesignOption"] = typeof(PreviewDesignOptionRequest), ["commitDesignOption"] = typeof(CommitDesignOptionRequest),
        ["discardDesignOptions"] = typeof(DiscardDesignOptionsRequest),
        ["ghInspectWorkbench"] = typeof(GhInspectWorkbenchRequest), ["ghDiagnoseNode"] = typeof(GhDiagnoseNodeRequest),
        ["ghTidyCanvas"] = typeof(GhTidyCanvasRequest),
        ["ghBakeOutputs"] = typeof(GhBakeOutputsRequest), ["ghSaveAsSkill"] = typeof(GhSaveAsSkillRequest),
        ["captureForMarkup"] = typeof(CaptureForMarkupRequest), ["applyParameters"] = typeof(ApplyParametersRequest),
        ["ready"] = typeof(ReadyRequest), ["sendPrompt"] = typeof(SendPromptRequest), ["stopRun"] = typeof(StopRunRequest),
        ["setThemePreference"] = typeof(SetThemePreferenceRequest),
        ["newChat"] = typeof(NewChatRequest), ["undoLastTurn"] = typeof(UndoLastTurnRequest), ["reloadSkills"] = typeof(ReloadSkillsRequest), ["setExecutionMode"] = typeof(SetExecutionModeRequest),
        ["resolveApproval"] = typeof(ResolveApprovalRequest), ["focusObject"] = typeof(FocusObjectRequest),
        ["focusSelection"] = typeof(FocusSelectionRequest), ["clearSelection"] = typeof(ClearSelectionRequest),
        ["setMcpBridgeAutoStart"] = typeof(SetMcpBridgeAutoStartRequest), ["setMcpBridge"] = typeof(SetMcpBridgeRequest),
        ["startMcpBridge"] = typeof(StartMcpBridgeRequest), ["stopMcpBridge"] = typeof(StopMcpBridgeRequest),
        ["probeMagpieGateway"] = typeof(ProbeMagpieGatewayRequest),
        ["previewDiff"] = typeof(PreviewDiffRequest), ["saveSettings"] = typeof(SaveSettingsRequest), ["refreshModels"] = typeof(RefreshModelsRequest)
    };
    private static readonly IReadOnlyDictionary<string, Type> Events = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["skillsUpdated"] = typeof(SkillsUpdatedEvent),
        ["connectionTested"] = typeof(ConnectionTestedEvent), ["constraintsUpdated"] = typeof(ConstraintsUpdatedEvent),
        ["designOptionsUpdated"] = typeof(DesignOptionSetPayload),
        ["ghCanvasExplained"] = typeof(GhCanvasExplainedEvent), ["ghTidyRejected"] = typeof(GhTidyRejectedEvent),
        ["ghWorkbenchUpdated"] = typeof(GhWorkbenchUpdatedEvent), ["ghSkillSaved"] = typeof(GhSkillSavedEvent),
        ["spatialInteractionsCleared"] = typeof(SpatialInteractionsClearedEvent), ["markupCaptured"] = typeof(MarkupCapturedEvent), ["parameterControls"] = typeof(ParameterControlsEvent),
        ["hydrated"] = typeof(HydratedEvent), ["streamDelta"] = typeof(StreamDeltaEvent), ["messageCommitted"] = typeof(MessageCommittedEvent),
        ["selectionChanged"] = typeof(SelectionChangedEvent),
        ["toolActivity"] = typeof(ToolActivityEvent), ["approvalRequested"] = typeof(ApprovalRequestedEvent),
        ["mcpBridgeStatusUpdated"] = typeof(McpBridgeStatusUpdatedEvent), ["mcpBridgeStatus"] = typeof(McpBridgeStatusEvent),
        ["magpieGatewayProbed"] = typeof(MagpieGatewayProbedEvent),
        ["diffUpdated"] = typeof(DiffUpdatedEvent), ["metricsUpdated"] = typeof(MetricsUpdatedEvent), ["runStateChanged"] = typeof(RunStateChangedEvent)
    };

    public static string SerializeRequest(string id, UiToHostRequest request) => Serialize(id, "request", request, Requests);
    public static string SerializeEvent(string id, HostToUiEvent message) => Serialize(id, "event", message, Events);
    public static bool IsWithinMessageLimit(string? json) => !string.IsNullOrWhiteSpace(json) && json.Length <= MaximumMessageCharacters;
    public static (string Id, UiToHostRequest Request) ParseRequest(string json)
    {
        var parsed = Parse(json, "request", Requests);
        return (parsed.Id, (UiToHostRequest)parsed.Value);
    }
    public static (string Id, HostToUiEvent Event) ParseEvent(string json)
    {
        var parsed = Parse(json, "event", Events);
        return (parsed.Id, (HostToUiEvent)parsed.Value);
    }

    private static string Serialize(string id, string kind, object value, IReadOnlyDictionary<string, Type> types)
    {
        if (value is null || string.IsNullOrWhiteSpace(id) || id.Length > 128) throw Invalid();
        var type = types.FirstOrDefault(x => x.Value == value.GetType()).Key;
        if (type is null) throw Invalid();
        try
        {
            var payload = JsonSerializer.SerializeToElement(value, value.GetType(), Options);
            if (!ValidPayload(type, payload)) throw Invalid();
            var json = JsonSerializer.Serialize(new UiBridgeEnvelope(kind, id, type, payload), Options);
            if (!IsWithinMessageLimit(json)) throw Invalid();
            return json;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException)
        {
            throw Invalid();
        }
    }

    private static (string Id, object Value) Parse(string json, string expectedKind, IReadOnlyDictionary<string, Type> types)
    {
        if (!IsWithinMessageLimit(json)) throw Invalid();
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32 });
            var envelope = document.RootElement;
            if (!Object(envelope, Required("kind", Text), Required("id", Id), Required("type", Id), Required("payload", AnyObject)) ||
                envelope.GetProperty("kind").GetString() != expectedKind) throw Invalid();
            string type = envelope.GetProperty("type").GetString()!;
            if (!types.TryGetValue(type, out var runtimeType) || !ValidPayload(type, envelope.GetProperty("payload"))) throw Invalid();
            var value = JsonSerializer.Deserialize(envelope.GetProperty("payload"), runtimeType, Options);
            return (envelope.GetProperty("id").GetString()!, value ?? throw Invalid());
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or ArgumentException or OverflowException)
        {
            // Never retain parser exceptions containing secret-bearing request data.
            throw Invalid();
        }
    }

    private static bool ValidPayload(string type, JsonElement p) => type switch
    {
        "openExternalUrl" or "followMagpie" or "saveOAuthProfile" or "oauthLogin" or "oauthLogout" or "discardTestCredential" => AuthProviderPayload(type, p),
        "setSkillEnabled" or "skillsUpdated" => SkillTogglePayload(type, p),
        "setMcpBridgeAutoStart" or "setMcpBridge" or "startMcpBridge" or "stopMcpBridge" or "probeMagpieGateway" or
            "mcpBridgeStatusUpdated" or "mcpBridgeStatus" or "magpieGatewayProbed" => MagpieBridgePayload(type, p),
        "testConnection" or "connectionTested" or "updateConstraints" or "constraintsUpdated" => OnboardingPayload(type, p),
        "ghInspectWorkbench" or "ghDiagnoseNode" or "ghBakeOutputs" or "ghSaveAsSkill" or "ghWorkbenchUpdated" or "ghSkillSaved" => GhWorkbenchPayload(type, p),
        "ready" or "stopRun" or "newChat" or "refreshModels" or "undoLastTurn" or "reloadSkills" => Object(p),
        "focusSelection" or "clearSelection" => Object(p, Required("documentId", Id)),
        "sendPrompt" => Object(p, Required("text", NonEmptyText), Required("architecturalMode", Boolean), Optional("slashCommand", Text), Optional("includeSelection", Boolean), Optional("documentId", Id),
            Optional("annotatedViewportImage", x => Text(x) && ViewportMarkupAttachment.IsValidPng(x.GetString())),
            Optional("markupNote", x => BoundedText(x, 2048)), Optional("cameraSummary", x => BoundedText(x, 2048)), Optional("markupCaptureId", Id), Optional("parametricMode", Boolean)),
        "captureForMarkup" => Object(p, Optional("width", x => IntegerBetween(x, 320, 1280)), Optional("height", x => IntegerBetween(x, 240, 960)), Optional("documentId", Id)),
        "markupCaptured" => Object(p, Required("viewportName", x => BoundedText(x, 256)), Required("cameraSummary", x => BoundedText(x, 2048)),
            Required("imageDataUrl", x => Text(x) && ViewportMarkupAttachment.IsValidPng(x.GetString())), Optional("captureId", Id), Optional("documentId", Id)),
        "spatialInteractionsCleared" => Object(p, Required("documentId", Text)),
        "designOptionsUpdated" => DesignOptionContract.SetJson(p),
        "previewDesignOption" or "commitDesignOption" => Object(p, Required("setId", OptionId), Required("optionId", OptionId)),
        "discardDesignOptions" => Object(p, Required("setId", OptionId)),
        "ghTidyCanvas" or "ghCanvasExplained" or "ghTidyRejected" => GhTidyPayload(type, p),
        "parameterControls" => ParameterCard(p),
        "applyParameters" => Object(p, Required("cardId", Id), Required("targetKind", x => Choice(x, "Grasshopper", "PythonSkill")),
            Required("targetId", Id), Required("values", ParameterValues), Required("commit", Boolean)),
        "setExecutionMode" => Object(p, Required("yolo", Boolean)),
        "setThemePreference" => Object(p, Required("theme", Theme)),
        "resolveApproval" => Object(p, Required("approvalId", Id), Required("approved", Boolean), Optional("mode", x => Choice(x, "preview", "apply"))),
        "focusObject" => Object(p, Required("objectId", GuidText)),
        "previewDiff" => Object(p, Required("enabled", Boolean)),
        "saveSettings" => Object(p, Required("providerKind", NonEmptyText), Required("baseUrl", NonEmptyText), Required("modelId", Text), Required("locale", Locale), Optional("apiKey", Text), Optional("autoStartMcpBridge", Boolean), Optional("theme", Theme), Optional("showDeveloperDetails", Boolean), Optional("architecturalMode", Boolean)),
        "hydrated" => Object(p, Required("locale", Locale), Required("settingsSummary", Settings), Required("models", x => Array(x, Model)),
            Required("skills", x => Array(x, Skill)), Required("yolo", Boolean), Required("documentName", Text), Required("units", Text),
            Required("canUndoLastTurn", Boolean), Required("documentId", Text), Optional("sessionSummary", x => Array(x, SessionSummary) && x.GetArrayLength() <= 40), Optional("selection", Selection), Optional("constraints", ConstraintList), Optional("constraintsUnavailable", Boolean), Optional("mcpBridge", McpStatus), Optional("theme", Theme)),
        "selectionChanged" => Object(p, Required("selection", Selection)),
        "streamDelta" => Object(p, Required("messageId", Id), Required("textDelta", Text)),
        "messageCommitted" => Object(p, Required("message", Message)),
        "toolActivity" => Object(p, Required("toolCallId", Id), Required("name", NonEmptyText), Required("status", x => Choice(x, "running", "done", "error")), Required("summary", Text), Optional("viewportImage", ViewportImage)),
        "approvalRequested" => Object(p, Required("approvalId", Id), Required("kind", x => Choice(x, "ToolWrite", "DesignBasis", "DestructiveChange", "EndpointSwitch")),
            Required("title", Text), Required("description", Text), Required("nonBypassable", Boolean)) &&
            (p.GetProperty("kind").GetString() == "ToolWrite" || p.GetProperty("nonBypassable").GetBoolean()),
        "diffUpdated" => Object(p, Required("created", x => Array(x, Diff)), Required("modified", x => Array(x, Diff)), Required("deleted", x => Array(x, Diff))),
        "metricsUpdated" => Object(p, Required("inputTokens", NullableCount), Required("outputTokens", NullableCount), Required("cachedInputTokens", NullableCount),
            Required("callsWithUsage", Count), Required("callsWithoutUsage", Count), Required("wallTimeMs", NonNegativeNumber)),
        "runStateChanged" => Object(p, Required("busy", Boolean), Optional("outcome", Text), Required("canUndoLastTurn", Boolean)) && (!p.GetProperty("busy").GetBoolean() || !p.GetProperty("canUndoLastTurn").GetBoolean()),
        _ => false
    };

    private static bool Theme(JsonElement value) => Choice(value, "system", "light", "dark");
    private static bool BoundedText(JsonElement value, int maximum) => Text(value) && value.GetString()!.Length <= maximum;
    private static bool IntegerBetween(JsonElement value, int minimum, int maximum) => value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var number) && number >= minimum && number <= maximum;
    private static bool FiniteNumber(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number);
    private static bool ParameterValues(JsonElement value)
    {
        if (!AnyObject(value)) return false;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(property => !string.IsNullOrWhiteSpace(property.Name) && property.Name.Length <= 128 &&
            keys.Add(property.Name) && keys.Count <= 32 && FiniteNumber(property.Value)) && keys.Count > 0;
    }
    private static bool ParameterCard(JsonElement value)
    {
        if (!Object(value, Required("cardId", Id), Required("title", x => BoundedText(x, 256)), Required("targetKind", x => Choice(x, "Grasshopper", "PythonSkill")),
            Required("targetId", Id), Required("controls", x => Array(x, ParameterControl)), Optional("documentId", Text))) return false;
        return ParameterCardRegistry.ValidControls(value.GetProperty("controls").Deserialize<ParameterControlItem[]>(Options));
    }
    private static bool ParameterControl(JsonElement value) => Object(value, Required("name", Id), Required("label", x => BoundedText(x, 256)),
        Required("min", FiniteNumber), Required("max", FiniteNumber), Required("step", FiniteNumber), Required("value", FiniteNumber), Optional("unit", x => BoundedText(x, 32)),
        Optional("kind", x => Choice(x, "slider", "toggle")));

    private static bool Settings(JsonElement p) => Object(p, Required("hasApiKey", Boolean), Required("providerKind", Text), Required("baseUrl", Text), Required("modelId", Text), Optional("maskedKeyHint", Text), Optional("autoStartMcpBridge", Boolean),
        Optional("oauthProfile", OAuthProfile), Optional("oauthStatus", OAuthStatus), Optional("magpieFollowing", Boolean), Optional("showDeveloperDetails", Boolean), Optional("architecturalMode", Boolean));
    private static bool Model(JsonElement p) => Object(p, Required("id", Text), Required("displayName", Text), Required("providerKind", Text), Optional("group", x => BoundedText(x, 256)), Optional("strategy", x => BoundedText(x, 256)));
    private static bool Skill(JsonElement p) => Object(p, Required("id", Id), Required("slashCommand", Text), Required("name", Text), Required("nameZh", Text), Required("description", Text), Required("descriptionZh", Text), Required("scope", x => Choice(x, "BuiltIn", "UserGlobal", "ProjectLocal")),
        Optional("category", x => NonEmptyText(x) && BoundedText(x, 64)), Optional("enabled", Boolean), Optional("alwaysOn", Boolean));
    private static bool Plan(JsonElement p) => Object(p, Required("id", Id), Required("title", Text), Required("status", x => Choice(x, "pending", "running", "done", "error")));
    private static bool Message(JsonElement p) => Object(p, Required("id", Id), Required("role", x => Choice(x, "user", "assistant", "system")), Required("text", Text), Optional("isError", Boolean), Optional("plan", x => Array(x, Plan)), Optional("viewportImage", ViewportImage), Optional("parameterControls", ParameterCard), Optional("designOptions", DesignOptionContract.SetJson));
    private static bool SessionSummary(JsonElement p) => Object(p, Required("role", x => Choice(x, "user", "assistant")), Required("text", x => Text(x) && x.GetString()!.Length <= 1200));
    private static bool ViewportImage(JsonElement p) => Text(p) && IsViewportImage(p.GetString()!);
    public static bool IsViewportImage(string value)
    {
        const string prefix = "data:image/png;base64,";
        if (!value.StartsWith(prefix + "iVBORw0KGgo", StringComparison.Ordinal) || value.Length > 11_184_834) return false;
        var data = value.AsSpan(prefix.Length);
        return data.Length % 4 == 0 && data.TrimEnd('=').IndexOfAnyExcept("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/".AsSpan()) < 0 &&
            data.Length - data.TrimEnd('=').Length <= 2;
    }
    private static bool Diff(JsonElement p) => Object(p, Required("objectId", GuidText), Required("label", Text));
    private static bool Selection(JsonElement p)
    {
        if (!Object(p, Required("count", Count), Required("objectIds", x => Array(x, GuidText) && x.GetArrayLength() <= SelectionSummary.MaximumObjectIds),
            Required("truncated", Boolean), Required("geometryCountsByType", AnyObject),
            Required("layerNames", x => Array(x, SelectionLabel) && x.GetArrayLength() <= SelectionSummary.MaximumObjectIds), Optional("boundingBoxMinMaxM", SelectionBounds))) return false;
        var count = p.GetProperty("count").GetInt32();
        var ids = p.GetProperty("objectIds").EnumerateArray().Select(x => Guid.Parse(x.GetString()!)).ToArray();
        if (ids.Length > count || ids.Distinct().Count() != ids.Length || count > ids.Length && !p.GetProperty("truncated").GetBoolean()) return false;
        var types = p.GetProperty("geometryCountsByType").EnumerateObject().ToArray();
        if (types.Length > SelectionSummary.MaximumObjectIds || types.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != types.Length ||
            types.Any(x => !CleanSelectionLabel(x.Name) || !Count(x.Value) || x.Value.GetInt32() == 0) || types.Sum(x => (long)x.Value.GetInt32()) != count) return false;
        return count != 0 || p.GetProperty("layerNames").GetArrayLength() == 0 && !p.TryGetProperty("boundingBoxMinMaxM", out _);
    }
    private static bool SelectionLabel(JsonElement p) => Text(p) && CleanSelectionLabel(p.GetString()!);
    private static bool CleanSelectionLabel(string value) => value.Length is > 0 and <= SelectionSummary.MaximumLabelLength && SelectionSummary.CleanLabel(value) == value;
    private static bool SelectionBounds(JsonElement p)
    {
        if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 6 || !p.EnumerateArray().All(x =>
            x.ValueKind == JsonValueKind.Number && x.TryGetDouble(out var n) && double.IsFinite(n))) return false;
        return p[0].GetDouble() <= p[3].GetDouble() && p[1].GetDouble() <= p[4].GetDouble() && p[2].GetDouble() <= p[5].GetDouble();
    }
    private readonly record struct Field(string Name, Func<JsonElement, bool> Check, bool Optional);
    private static Field Required(string name, Func<JsonElement, bool> check) => new(name, check, false);
    private static Field Optional(string name, Func<JsonElement, bool> check) => new(name, check, true);
    private static bool Object(JsonElement value, params Field[] fields)
    {
        if (!AnyObject(value)) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            var field = fields.FirstOrDefault(x => x.Name == property.Name);
            if (!seen.Add(property.Name) || field.Check is null || !field.Check(property.Value)) return false;
        }
        return fields.All(x => x.Optional || seen.Contains(x.Name));
    }
    private static bool AnyObject(JsonElement value) => value.ValueKind == JsonValueKind.Object;
    private static bool Array(JsonElement value, Func<JsonElement, bool> item) => value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= 10_000 && value.EnumerateArray().All(item);
    private static bool Text(JsonElement value) => value.ValueKind == JsonValueKind.String;
    private static bool NonEmptyText(JsonElement value) => Text(value) && !string.IsNullOrWhiteSpace(value.GetString());
    private static bool OptionId(JsonElement value) => Text(value) && DesignOptionContract.Identifier(value.GetString());
    private static bool Id(JsonElement value) => NonEmptyText(value) && value.GetString()!.Length <= 128;
    private static bool GuidText(JsonElement value) => Text(value) && Guid.TryParse(value.GetString(), out var id) && id != Guid.Empty;
    private static bool Boolean(JsonElement value) => value.ValueKind is JsonValueKind.True or JsonValueKind.False;
    private static bool Choice(JsonElement value, params string[] choices) => Text(value) && choices.Contains(value.GetString(), StringComparer.Ordinal);
    private static bool Locale(JsonElement value) => Choice(value, "en", "zh-CN");
    private static bool Count(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) && number >= 0;
    private static bool NullableCount(JsonElement value) => value.ValueKind == JsonValueKind.Null || value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) && number >= 0;
    private static bool NonNegativeNumber(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number) && number >= 0;
    private static InvalidOperationException Invalid() => HostI18n.Error("host.bridge.invalid");
}
