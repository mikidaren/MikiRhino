using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;

namespace MikiRhino.Core.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class ProviderEndpointConfig
{
    [JsonConstructor]
    public ProviderEndpointConfig(ProviderKind kind, string baseUrl, string modelId = "", string profileId = "default",
        bool allowMissingKeyForLoopback = false, IReadOnlyDictionary<string, string>? headers = null)
    {
        BaseUri = EndpointValidator.ValidateAndNormalize(kind, baseUrl, allowMissingKeyForLoopback);
        if (modelId is null || modelId.Any(char.IsControl)) throw I18nCatalog.Error("settings.invalid");
        if (string.IsNullOrWhiteSpace(profileId) || profileId.Any(char.IsControl))
            throw I18nCatalog.Error("secret.invalidProfile");
        var safeHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in headers ?? new Dictionary<string, string>())
        {
            if (!(name.Equals("OpenAI-Organization", StringComparison.OrdinalIgnoreCase) ||
                  name.Equals("OpenAI-Project", StringComparison.OrdinalIgnoreCase) ||
                  name.Equals("anthropic-beta", StringComparison.OrdinalIgnoreCase)) ||
                string.IsNullOrWhiteSpace(value) || value.Any(c => c < ' ' || c > '~') || !safeHeaders.TryAdd(name, value))
                throw I18nCatalog.Error("endpoint.invalidHeaders");
        }
        Kind = kind;
        BaseUrl = BaseUri.AbsoluteUri;
        ModelId = modelId;
        ProfileId = profileId;
        AllowMissingKeyForLoopback = allowMissingKeyForLoopback;
        Headers = new ReadOnlyDictionary<string, string>(safeHeaders);
    }

    public ProviderKind Kind { get; }
    public string BaseUrl { get; }
    public string ModelId { get; }
    public string ProfileId { get; }
    public bool AllowMissingKeyForLoopback { get; }
    public IReadOnlyDictionary<string, string> Headers { get; }
    [JsonIgnore] public Uri BaseUri { get; }
    public override string ToString() => EndpointValidator.RedactForDiagnostics(this);
}
