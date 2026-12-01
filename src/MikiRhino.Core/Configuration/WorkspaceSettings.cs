using System.Text.Json.Serialization;

namespace MikiRhino.Core.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorkspaceSettings
{
    public ProviderEndpointConfig Endpoint { get; init; } = new(ProviderKind.OpenAiCompatible, "https://api.openai.com");
    public string Locale { get; init; } = "en";
    public bool Yolo { get; init; }
    private readonly IReadOnlyList<string> _disabledSkillIds = [];
    public IReadOnlyList<string> DisabledSkillIds
    {
        get => _disabledSkillIds;
        init => _disabledSkillIds = Array.AsReadOnly((value ?? []).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }
}
