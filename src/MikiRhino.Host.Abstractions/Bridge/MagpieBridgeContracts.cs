using System.Text.Json;
using MikiRhino.Core.Security;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record SetMcpBridgeAutoStartRequest(bool AutoStart) : UiToHostRequest;
// The short name in the S9-01 contract remains accepted for Marketplace integrations.
public sealed record SetMcpBridgeRequest(bool AutoStart) : UiToHostRequest;
public sealed record StartMcpBridgeRequest : UiToHostRequest;
public sealed record StopMcpBridgeRequest : UiToHostRequest;
public sealed record ProbeMagpieGatewayRequest(string? BaseUrl = null) : UiToHostRequest;

/// <summary>Sanitized status. This type intentionally has no auth scheme, token or credential field.</summary>
public sealed record McpBridgeStatus(bool Running, bool AutoStart, string? EndpointUrl = null, string? ActiveDocumentName = null, int? Pid = null);
public record McpBridgeStatusEvent(bool Running, bool AutoStart, string? EndpointUrl = null, string? ActiveDocumentName = null, int? Pid = null) : HostToUiEvent;
public sealed record McpBridgeStatusUpdatedEvent(bool Running, bool AutoStart, string? EndpointUrl = null, string? ActiveDocumentName = null, int? Pid = null)
    : McpBridgeStatusEvent(Running, AutoStart, EndpointUrl, ActiveDocumentName, Pid);
public sealed record MagpieGatewayModel(string Id, string? Group = null, string? Strategy = null);
public sealed record MagpieGatewayProbedEvent(bool Reachable, string NormalizedBaseUrl, IReadOnlyList<MagpieGatewayModel> Models, string? ErrorKey = null,
    string? ModelId = null, bool? Following = null) : HostToUiEvent;

public static partial class UiBridgeCodec
{
    private static bool MagpieBridgePayload(string type, JsonElement payload) => type switch
    {
        "setMcpBridge" or "setMcpBridgeAutoStart" => Object(payload, Required("autoStart", Boolean)),
        "startMcpBridge" or "stopMcpBridge" => Object(payload),
        "probeMagpieGateway" => Object(payload, Optional("baseUrl", value => BoundedText(value, 2048))),
        "mcpBridgeStatus" or "mcpBridgeStatusUpdated" => McpStatus(payload),
        "magpieGatewayProbed" => Object(payload, Required("reachable", Boolean), Required("normalizedBaseUrl", value =>
                Text(value) && (value.GetString()!.Length == 0 || LocalUrl(value))),
            Required("models", value => Array(value, model => Object(model, Required("id", id => BoundedText(id, 256) && NonEmptyText(id)),
                Optional("group", group => BoundedText(group, 256)), Optional("strategy", strategy => BoundedText(strategy, 256)))) && value.GetArrayLength() <= 4096),
            Optional("modelId", value => BoundedText(value, 256) && !value.GetString()!.Any(char.IsControl)), Optional("following", Boolean),
            Optional("errorKey", value => Choice(value, "magpie.unsafeEndpoint", "magpie.unreachable", "magpie.timeout", "magpie.responseTooLarge", "magpie.invalidResponse",
                "magpie.connectionMissing", "magpie.connectionUnsafePath", "magpie.connectionTooLarge", "magpie.connectionInvalid", "magpie.connectionReadFailed", "magpie.invalidApiKey"))),
        _ => false
    };

    private static bool McpStatus(JsonElement payload) => Object(payload, Required("running", Boolean), Required("autoStart", Boolean),
        Optional("endpointUrl", LocalUrl), Optional("activeDocumentName", value => BoundedText(value, 4096)), Optional("pid", value => IntegerBetween(value, 1, int.MaxValue))) &&
        (!payload.GetProperty("running").GetBoolean() || payload.TryGetProperty("endpointUrl", out _) && payload.TryGetProperty("pid", out _));

    private static bool LocalUrl(JsonElement value)
    {
        if (!Text(value) || value.GetString()!.Length > 2048) return false;
        try { _ = LocalBridgeEndpoint.Validate(value.GetString()!); return true; }
        catch (InvalidOperationException) { return false; }
    }
}
