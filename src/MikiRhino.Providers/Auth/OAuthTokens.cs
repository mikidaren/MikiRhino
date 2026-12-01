using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Configuration;

namespace MikiRhino.Providers.Auth;

/// <summary>Secret-bearing result; serialize only the dedicated protected-storage envelope.</summary>
public sealed class OAuthTokens
{
    internal OAuthTokens(string accessToken, string? refreshToken, DateTimeOffset expiresAtUtc,
        string? accountLabel, string issuer, string acquisitionProfileFingerprint)
    {
        AccessToken = accessToken; RefreshToken = refreshToken; ExpiresAtUtc = expiresAtUtc;
        AccountLabel = accountLabel; Issuer = issuer;
        AcquisitionProfileFingerprint = acquisitionProfileFingerprint;
    }

    [JsonIgnore] public string AccessToken { get; }
    [JsonIgnore] public string? RefreshToken { get; }
    [JsonIgnore] internal string AcquisitionProfileFingerprint { get; }
    public DateTimeOffset ExpiresAtUtc { get; }
    public string? AccountLabel { get; }
    public string Issuer { get; }
    public override string ToString() => "OAuthTokens (protected)";
}

/// <summary>Acquisition provenance from the configured client, never from unverified token claims.</summary>
internal static class OAuthProfileBinding
{
    internal static string Fingerprint(OAuthProviderProfile profile)
    {
        var values = new[] { profile.Id, new Uri(profile.AuthorizationEndpoint).AbsoluteUri,
            new Uri(profile.TokenEndpoint).AbsoluteUri, profile.ClientId, profile.Scope, profile.AccountLabel };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values))));
    }
}

public sealed record OAuthStatus(bool IsLoggedIn, DateTimeOffset? ExpiresAtUtc,
    string? AccountLabel, string? Issuer);
