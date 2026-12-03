using System.Text.Json.Serialization;

namespace MikiRhino.Core.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WorkspaceSettings
{
    public ProviderEndpointConfig Endpoint { get; init; } = new(ProviderKind.OpenAiCompatible, "https://api.openai.com");
    // Explicit false must be persisted: missing values enable the bridge for a new installation.
    public bool AutoStartMcpBridge { get; init; } = true;
    public bool ShowDeveloperDetails { get; init; }
    public bool ArchitecturalMode { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MagpieModelSourceFingerprint { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ToolbarInitialized { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OAuthProviderProfile? OAuthProfile { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? OAuthApiBaseUrl { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool OAuthEnabled { get; init; }
    public string Locale { get; init; } = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh-CN" : "en";
    private string theme = "system";
    // Older settings files may contain a retired theme name. Keep them loadable.
    public string Theme { get => theme; init => theme = value is "light" or "dark" ? value : "system"; }
    public bool Yolo { get; init; } = true;
    private readonly IReadOnlyList<string> _disabledSkillIds = [];
    public IReadOnlyList<string> DisabledSkillIds
    {
        get => _disabledSkillIds;
        init => _disabledSkillIds = Array.AsReadOnly((value ?? []).Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray());
    }
}
