using System.Text.Json.Serialization;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Configuration;

/// <summary>A registered public OAuth client. This configuration contains no client secret.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class OAuthProviderProfile
{
    [JsonConstructor]
    public OAuthProviderProfile(string id, string authorizationEndpoint, string tokenEndpoint,
        string clientId, string scope = "", string? accountLabel = null)
    {
        Id = id; AuthorizationEndpoint = authorizationEndpoint; TokenEndpoint = tokenEndpoint;
        ClientId = clientId; Scope = scope; AccountLabel = accountLabel;
    }

    public string Id { get; }
    public string AuthorizationEndpoint { get; }
    public string TokenEndpoint { get; }
    public string ClientId { get; }
    public string Scope { get; }
    public string? AccountLabel { get; }
    // Display provenance only; this is not an assertion of verified OpenID identity.
    [JsonIgnore] public string Issuer => new Uri(AuthorizationEndpoint).GetLeftPart(UriPartial.Authority);

    public void Validate()
    {
        if (!Text(Id, 128, required: true) || !Text(ClientId, 1024, required: true) ||
            !Text(Scope, 2048, required: false) || AccountLabel is not null && !Text(AccountLabel, 128, required: true))
            throw I18nCatalog.Error("auth.invalidProfile");
        ValidateEndpoint(AuthorizationEndpoint);
        ValidateEndpoint(TokenEndpoint);
    }

    private static bool Text(string? value, int limit, bool required) => value is not null &&
        value.Length <= limit && (!required || !string.IsNullOrWhiteSpace(value)) && !value.Any(char.IsControl);

    private static void ValidateEndpoint(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 4096 || value != value.Trim() ||
            value.Any(char.IsControl) || value.Contains('\\') || value.Contains('?') || value.Contains('#') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 ||
            value[(value.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('/')[0].Contains('@'))
            throw I18nCatalog.Error("auth.invalidProfile");
    }

    public override string ToString() => "OAuthProviderProfile";
}
