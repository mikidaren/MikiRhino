using System.Text.Json.Serialization;

namespace MikiRhino.Core.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorkspaceSettings
{
    public ProviderEndpointConfig Endpoint { get; init; } = new(ProviderKind.OpenAiCompatible, "https://api.openai.com");
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoStartMcpBridge { get; init; }
    public string Locale { get; init; } = "en";
    public bool Yolo { get; init; }
}
