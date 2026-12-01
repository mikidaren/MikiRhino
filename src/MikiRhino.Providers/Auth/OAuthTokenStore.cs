using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;

namespace MikiRhino.Providers.Auth;

/// <summary>Protected token persistence and serialized refresh/logout, bound to a configured API audience.</summary>
public sealed class OAuthTokenStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 8 };
    private readonly ISecretStore secretStore;
    private readonly TimeProvider clock;
    private readonly OAuthTokenClient client;
    private readonly bool allowHttpLoopback;
    private readonly SemaphoreSlim gate = new(1, 1);

    public OAuthTokenStore(ISecretStore secretStore, TimeProvider? timeProvider = null)
        : this(secretStore, timeProvider, false) { }

    internal OAuthTokenStore(ISecretStore secretStore, TimeProvider? timeProvider, bool allowHttpLoopback,
        HttpMessageHandler? handler = null)
    {
        this.secretStore = secretStore; clock = timeProvider ?? TimeProvider.System;
        this.allowHttpLoopback = allowHttpLoopback;
        client = new OAuthTokenClient(clock, allowHttpLoopback, handler);
    }

    public async Task SaveAsync(string profileId, OAuthProviderProfile profile, string apiBaseUrl,
        OAuthTokens tokens, CancellationToken cancellationToken = default)
    {
        var fingerprint = Fingerprint(profile, apiBaseUrl);
        if (!ValidTokens(tokens) || tokens.ExpiresAtUtc <= clock.GetUtcNow() ||
            tokens.AccountLabel != profile.AccountLabel || tokens.Issuer != profile.Issuer ||
            tokens.AcquisitionProfileFingerprint != OAuthProfileBinding.Fingerprint(profile))
            throw I18nCatalog.Error("auth.invalidToken");
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await WriteAsync(Key(profileId), fingerprint, tokens, cancellationToken).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    public async Task<OAuthStatus> GetStatusAsync(string profileId, OAuthProviderProfile profile, string apiBaseUrl,
        CancellationToken cancellationToken = default)
    {
        var fingerprint = Fingerprint(profile, apiBaseUrl);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var tokens = await ReadAsync(Key(profileId), fingerprint, profile, cancellationToken).ConfigureAwait(false);
            var available = tokens is not null && (tokens.ExpiresAtUtc > clock.GetUtcNow() || tokens.RefreshToken is not null);
            return available ? new OAuthStatus(true, tokens!.ExpiresAtUtc, tokens.AccountLabel, tokens.Issuer)
                : new OAuthStatus(false, null, null, null);
        }
        finally { gate.Release(); }
    }

    public async Task<string?> GetValidAccessTokenAsync(string profileId, OAuthProviderProfile profile, string apiBaseUrl,
        CancellationToken cancellationToken = default)
    {
        var fingerprint = Fingerprint(profile, apiBaseUrl);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var key = Key(profileId);
            var tokens = await ReadAsync(key, fingerprint, profile, cancellationToken).ConfigureAwait(false);
            if (tokens is null) return null;
            if (tokens.ExpiresAtUtc > clock.GetUtcNow().AddSeconds(60)) return tokens.AccessToken;
            if (tokens.RefreshToken is null) return tokens.ExpiresAtUtc > clock.GetUtcNow() ? tokens.AccessToken : null;
            var refreshed = await client.RefreshAsync(profile, tokens.RefreshToken, cancellationToken).ConfigureAwait(false);
            await WriteAsync(key, fingerprint, refreshed, cancellationToken).ConfigureAwait(false);
            return refreshed.AccessToken;
        }
        finally { gate.Release(); }
    }

    public async Task ClearAsync(string profileId, CancellationToken cancellationToken = default)
    {
        var key = Key(profileId);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            try { await secretStore.DeleteSecretAsync(key, cancellationToken).ConfigureAwait(false); }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { throw new OperationCanceledException(cancellationToken); }
            catch { throw I18nCatalog.Error("auth.storageFailed"); }
        }
        finally { gate.Release(); }
    }

    private async Task<OAuthTokens?> ReadAsync(string key, string fingerprint, OAuthProviderProfile profile,
        CancellationToken cancellationToken)
    {
        try
        {
            var json = await secretStore.GetSecretAsync(key, cancellationToken).ConfigureAwait(false);
            if (json is null) return null;
            if (json.Length > OAuthTokenClient.MaximumResponseBytes) throw I18nCatalog.Error("auth.storageFailed");
            var envelope = JsonSerializer.Deserialize<TokenEnvelope>(json, JsonOptions);
            if (envelope is null || envelope.Version != 1) throw I18nCatalog.Error("auth.storageFailed");
            if (envelope.ProfileFingerprint != fingerprint) return null;
            var tokens = new OAuthTokens(envelope.AccessToken, envelope.RefreshToken, envelope.ExpiresAtUtc,
                envelope.AccountLabel, envelope.Issuer, envelope.AcquisitionProfileFingerprint);
            if (!ValidTokens(tokens) || tokens.AccountLabel != profile.AccountLabel || tokens.Issuer != profile.Issuer ||
                tokens.AcquisitionProfileFingerprint != OAuthProfileBinding.Fingerprint(profile))
                throw I18nCatalog.Error("auth.storageFailed");
            return tokens;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { throw new OperationCanceledException(cancellationToken); }
        catch { throw I18nCatalog.Error("auth.storageFailed"); }
    }

    private async Task WriteAsync(string key, string fingerprint, OAuthTokens tokens, CancellationToken cancellationToken)
    {
        // This DTO is the only serialization path for raw tokens and only reaches ISecretStore.
        var envelope = new TokenEnvelope
        {
            Version = 1, ProfileFingerprint = fingerprint, AccessToken = tokens.AccessToken,
            AcquisitionProfileFingerprint = tokens.AcquisitionProfileFingerprint,
            RefreshToken = tokens.RefreshToken, ExpiresAtUtc = tokens.ExpiresAtUtc,
            AccountLabel = tokens.AccountLabel, Issuer = tokens.Issuer
        };
        try { await secretStore.SetSecretAsync(key, JsonSerializer.Serialize(envelope, JsonOptions), cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { throw new OperationCanceledException(cancellationToken); }
        catch { throw I18nCatalog.Error("auth.storageFailed"); }
    }

    private bool ValidTokens(OAuthTokens tokens) => OAuthTokenClient.ValidToken(tokens.AccessToken) &&
        (tokens.RefreshToken is null || OAuthTokenClient.ValidRefreshToken(tokens.RefreshToken)) &&
        tokens.ExpiresAtUtc != default && tokens.ExpiresAtUtc <= clock.GetUtcNow().AddDays(366);

    private string Fingerprint(OAuthProviderProfile profile, string apiBaseUrl)
    {
        OAuthTokenClient.ValidateProfile(profile, allowHttpLoopback);
        var audience = EndpointValidator.ValidateAndNormalize(ProviderKind.Anthropic, apiBaseUrl, false).AbsoluteUri.TrimEnd('/');
        var values = new[] { OAuthProfileBinding.Fingerprint(profile), audience };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(values))));
    }

    private static string Key(string profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId) || profileId.Length > 128 || profileId.Any(char.IsControl))
            throw I18nCatalog.Error("auth.invalidProfile");
        return "oauth-v1-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profileId)));
    }

    public void Dispose() { client.Dispose(); gate.Dispose(); }

    private sealed class TokenEnvelope
    {
        public int Version { get; init; }
        public string ProfileFingerprint { get; init; } = "";
        public string AcquisitionProfileFingerprint { get; init; } = "";
        public string AccessToken { get; init; } = "";
        public string? RefreshToken { get; init; }
        public DateTimeOffset ExpiresAtUtc { get; init; }
        public string? AccountLabel { get; init; }
        public string Issuer { get; init; } = "";
        public override string ToString() => "OAuthTokenEnvelope (protected)";
    }
}
