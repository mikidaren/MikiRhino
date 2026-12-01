using System.Text.Json.Serialization;

namespace MikiRhino.McpServer;

/// <summary>Native, current-user discovery credential. Never serialize into the UI bridge.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record McpBridgeDescriptor
{
    public int SchemaVersion { get; init; } = 1;
    public string Product { get; init; } = "MikiRhino";
    public string Version { get; init; } = "";
    public int Pid { get; init; } = Environment.ProcessId;
    public string RhinoVersion { get; init; } = "";
    public string EndpointUrl { get; init; } = "";
    public string AuthScheme { get; init; } = "Bearer";
    public string Token { get; init; } = "";
    public string ActiveDocumentName { get; init; } = "";
    public uint ActiveDocumentSerial { get; init; }
    public IReadOnlyList<string> Capabilities { get; init; } = [];
    public DateTimeOffset UpdatedAtUtc { get; init; } = DateTimeOffset.UtcNow;
    public override string ToString() => nameof(McpBridgeDescriptor) + " { Credential = [REDACTED] }";
}
