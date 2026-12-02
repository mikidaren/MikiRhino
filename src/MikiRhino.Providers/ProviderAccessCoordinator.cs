using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Auth;
using MikiRhino.Providers.Discovery;

namespace MikiRhino.Providers;

/// <summary>Native, scoped credentials for the existing router/session. Runtime profiles never reach persistent settings.</summary>
public sealed class ProviderAccessCoordinator(ISecretStore persistent, MagpieConnectionReader magpie, OAuthTokenStore oauth) : ISecretStore
{
    private const string RuntimePrefix = "runtime-";
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<string?>>> readers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> redactions = new(StringComparer.Ordinal);
    private ProviderEndpointConfig? discoveredGateway;

    public bool HasDiscoveredGateway(ProviderEndpointConfig endpoint) => endpoint.Kind == ProviderKind.MagpieGateway &&
        Volatile.Read(ref discoveredGateway) is { } gateway && gateway.BaseUrl.TrimEnd('/') == endpoint.BaseUrl.TrimEnd('/');

    public async Task<WorkspaceSettings> CaptureMagpieModelSelectionAsync(WorkspaceSettings settings,
        WorkspaceSettings? previous = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var endpoint = settings.Endpoint;
        if (endpoint.Kind != ProviderKind.MagpieGateway) return settings with { MagpieModelSourceFingerprint = null };
        // Saving appearance or language must not re-anchor an older choice to a newly changed Magpie route.
        if (previous?.Endpoint.Kind == ProviderKind.MagpieGateway && previous.Endpoint.BaseUrl == endpoint.BaseUrl &&
            previous.Endpoint.ModelId == endpoint.ModelId) return settings with { MagpieModelSourceFingerprint = previous.MagpieModelSourceFingerprint };
        string? source = null;
        var file = await magpie.ReadAsync(ct).ConfigureAwait(false);
        if (file.Connection is { } connection && connection.BaseUrl.TrimEnd('/') == endpoint.BaseUrl.TrimEnd('/'))
            source = MagpieSelectionSource(connection.BaseUrl, connection.Model);
        else if (file.Status == MagpieConnectionReadStatus.Missing && Volatile.Read(ref discoveredGateway) is { } gateway &&
            gateway.BaseUrl.TrimEnd('/') == endpoint.BaseUrl.TrimEnd('/')) source = MagpieSelectionSource(gateway.BaseUrl);
        return settings with { MagpieModelSourceFingerprint = source };
    }

    internal static string MagpieSelectionSource(string baseUrl, string? sourceModel = null) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((sourceModel is null ? "gateway\n" : "file\n") +
            baseUrl.TrimEnd('/') + "\n" + sourceModel)));

    internal static bool HasMagpieSelection(WorkspaceSettings settings, string baseUrl, string source) =>
        settings.Endpoint.Kind == ProviderKind.MagpieGateway && settings.Endpoint.BaseUrl.TrimEnd('/') == baseUrl.TrimEnd('/') &&
        !string.IsNullOrWhiteSpace(settings.Endpoint.ModelId) && settings.MagpieModelSourceFingerprint == source;

    public static ProviderEndpointConfig ResolveMagpieFileEndpoint(WorkspaceSettings settings, MagpieConnection connection) =>
        new(ProviderKind.MagpieGateway, connection.BaseUrl,
            HasMagpieSelection(settings, connection.BaseUrl, MagpieSelectionSource(connection.BaseUrl, connection.Model))
                ? settings.Endpoint.ModelId : connection.Model, allowMissingKeyForLoopback: true);

    public void UseDiscoveredGateway(MagpieAutoDiscoveryResult result)
    {
        // A later connection file becomes authoritative and retires an earlier anonymous fallback.
        var endpoint = result.Endpoint;
        Volatile.Write(ref discoveredGateway, !result.UsesConnectionFile && result.Models.Count > 0 &&
            LocalBridgeEndpoint.Validate(endpoint.BaseUrl).Scheme == Uri.UriSchemeHttp ? endpoint : null);
    }

    public async Task<ProviderAccessLease> ResolveAsync(WorkspaceSettings settings, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var endpoint = settings.Endpoint;
        if (endpoint.Kind == ProviderKind.MagpieGateway)
        {
            var manual = await persistent.GetSecretAsync(endpoint.ProfileId, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(manual))
            {
                if (LocalBridgeEndpoint.Validate(endpoint.BaseUrl).Scheme != Uri.UriSchemeHttp)
                    throw I18nCatalog.Error("magpie.unsafeEndpoint");
                Remember(manual);
                return Bind(endpoint, _ => Task.FromResult<string?>(manual), false);
            }
            var result = await magpie.ReadAsync(ct).ConfigureAwait(false);
            var discovered = Volatile.Read(ref discoveredGateway);
            if (result.Status == MagpieConnectionReadStatus.Missing && discovered is not null &&
                endpoint.BaseUrl == discovered.BaseUrl && !string.IsNullOrWhiteSpace(endpoint.ModelId))
                return Bind(endpoint, _ => Task.FromResult<string?>(null), true);
            var connection = result.Connection ?? throw I18nCatalog.Error(result.ErrorKey ?? "magpie.connectionInvalid");
            Volatile.Write(ref discoveredGateway, null);
            Remember(connection.ApiKey);
            return Bind(ResolveMagpieFileEndpoint(settings, connection), _ => Task.FromResult<string?>(connection.ApiKey), true);
        }
        if (UsesOAuth(settings, endpoint))
        {
            async Task<string?> Read(CancellationToken token)
            {
                var secret = await oauth.GetValidAccessTokenAsync(endpoint.ProfileId, settings.OAuthProfile!, settings.OAuthApiBaseUrl!, token).ConfigureAwait(false);
                if (string.IsNullOrEmpty(secret)) throw I18nCatalog.Error("auth.signInRequired");
                Remember(secret);
                return secret;
            }
            _ = await Read(ct).ConfigureAwait(false);
            return Bind(endpoint, Read, false);
        }
        return new ProviderAccessLease(endpoint, false, () => { });
    }

    public static bool UsesOAuth(WorkspaceSettings settings, ProviderEndpointConfig endpoint) =>
        settings.OAuthEnabled && settings.OAuthProfile is not null && settings.OAuthApiBaseUrl is not null &&
        endpoint.Kind == ProviderKind.OpenAiCompatible &&
        ModelProviderRouter.GetEndpointFingerprint(endpoint) == ModelProviderRouter.GetEndpointFingerprint(
            new ProviderEndpointConfig(ProviderKind.OpenAiCompatible, settings.OAuthApiBaseUrl));

    private ProviderAccessLease Bind(ProviderEndpointConfig endpoint, Func<CancellationToken, Task<string?>> read, bool following)
    {
        var id = RuntimePrefix + Guid.NewGuid().ToString("N");
        readers[id] = read;
        var runtime = new ProviderEndpointConfig(endpoint.Kind, endpoint.BaseUrl, endpoint.ModelId, id,
            endpoint.AllowMissingKeyForLoopback, endpoint.Headers);
        return new ProviderAccessLease(runtime, following, () => readers.TryRemove(id, out _));
    }

    public async Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        if (readers.TryGetValue(profileKey, out var read)) return await read(cancellationToken).ConfigureAwait(false);
        if (profileKey.StartsWith(RuntimePrefix, StringComparison.Ordinal)) throw I18nCatalog.Error("provider.keyRequired");
        var key = await persistent.GetSecretAsync(profileKey, cancellationToken).ConfigureAwait(false);
        Remember(key);
        return key;
    }

    // Writes stay on the existing persistent store; scoped profiles are deliberately read-only.
    public Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default) =>
        profileKey.StartsWith(RuntimePrefix, StringComparison.Ordinal) ? throw I18nCatalog.Error("secret.invalidProfile") :
            persistent.SetSecretAsync(profileKey, secret, cancellationToken);
    public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default) =>
        profileKey.StartsWith(RuntimePrefix, StringComparison.Ordinal) ? throw I18nCatalog.Error("secret.invalidProfile") :
            persistent.DeleteSecretAsync(profileKey, cancellationToken);

    private void Remember(string? value) { if (!string.IsNullOrEmpty(value)) redactions.TryAdd(value, 0); }
    public string[] GetRedactionValues() => redactions.Keys.ToArray();
    public string Redact(string text)
    {
        foreach (var secret in redactions.Keys.OrderByDescending(value => value.Length)) text = text.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        return text;
    }
    public override string ToString() => nameof(ProviderAccessCoordinator);
}

public sealed class ProviderAccessLease(ProviderEndpointConfig endpoint, bool followingMagpie, Action release) : IDisposable
{
    private int disposed;
    public ProviderEndpointConfig Endpoint { get; } = endpoint;
    public bool FollowingMagpie { get; } = followingMagpie;
    public void Dispose() { if (Interlocked.Exchange(ref disposed, 1) == 0) release(); }
    public override string ToString() => nameof(ProviderAccessLease);
}
