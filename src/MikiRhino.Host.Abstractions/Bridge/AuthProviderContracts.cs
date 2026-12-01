using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record OpenExternalUrlRequest(string Url) : UiToHostRequest;
public sealed record FollowMagpieRequest : UiToHostRequest;
public sealed record OAuthLoginRequest : UiToHostRequest;
public sealed record OAuthLogoutRequest : UiToHostRequest;
public sealed record DiscardTestCredentialRequest : UiToHostRequest;
public sealed record SaveOAuthProfileRequest(string ProviderId, string AuthorizationEndpoint, string TokenEndpoint,
    string ClientId, string Scope, string? ApiBaseUrl = null) : UiToHostRequest;
public sealed record OAuthProfileSummary(string ProviderId, string AuthorizationEndpoint, string TokenEndpoint,
    string ClientId, string Scope, string? ApiBaseUrl = null);
public sealed record OAuthStatusSummary(bool Configured, bool SignedIn, string? AccountLabel = null, bool? SigningIn = null);

public static partial class UiBridgeCodec
{
    private static bool AuthProviderPayload(string type, JsonElement value) => type switch
    {
        "openExternalUrl" => Object(value, Required("url", url => Text(url) && ExternalUrlPolicy.IsAllowed(url.GetString()))),
        "saveOAuthProfile" => OAuthProfile(value),
        _ => Object(value)
    };

    private static bool OAuthProfile(JsonElement value)
    {
        if (!Object(value, Required("providerId", v => NonEmptyText(v) && BoundedText(v, 128)),
            Required("authorizationEndpoint", v => BoundedText(v, 4096)), Required("tokenEndpoint", v => BoundedText(v, 4096)),
            Required("clientId", v => NonEmptyText(v) && BoundedText(v, 1024)), Required("scope", v => BoundedText(v, 2048)),
            Optional("apiBaseUrl", HttpsApiUrl))) return false;
        try
        {
            new OAuthProviderProfile(value.GetProperty("providerId").GetString()!, value.GetProperty("authorizationEndpoint").GetString()!,
                value.GetProperty("tokenEndpoint").GetString()!, value.GetProperty("clientId").GetString()!, value.GetProperty("scope").GetString()!).Validate();
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    private static bool HttpsApiUrl(JsonElement value)
    {
        if (!Text(value) || value.GetString()!.Length > 2048) return false;
        try { return EndpointValidator.ValidateAndNormalize(ProviderKind.OpenAiCompatible, value.GetString()!, false).Scheme == Uri.UriSchemeHttps; }
        catch (InvalidOperationException) { return false; }
    }

    private static bool OAuthStatus(JsonElement value) => Object(value, Required("configured", Boolean), Required("signedIn", Boolean),
        Optional("accountLabel", v => BoundedText(v, 128) && !v.GetString()!.Any(char.IsControl)), Optional("signingIn", Boolean)) &&
        (!value.GetProperty("signedIn").GetBoolean() || value.GetProperty("configured").GetBoolean());
}
