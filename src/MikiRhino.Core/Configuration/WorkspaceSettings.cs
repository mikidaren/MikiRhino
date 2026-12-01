using System.Text.Json.Serialization;

namespace MikiRhino.Core.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorkspaceSettings
{
    public ProviderEndpointConfig Endpoint { get; init; } = new(ProviderKind.OpenAiCompatible, "https://api.openai.com");
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoStartMcpBridge { get; init; }
    public string Locale { get; init; } = "en";
    private string theme = "system";
    // Older settings files may contain a retired theme name. Keep them loadable.
    public string Theme { get => theme; init => theme = value is "light" or "dark" ? value : "system"; }
    public bool Yolo { get; init; }
}
