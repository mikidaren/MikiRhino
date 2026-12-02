using System.Diagnostics;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Providers;
using MikiRhino.Providers.Auth;
using MikiRhino.Providers.Discovery;

namespace MikiRhino.Plugin.UI;

public sealed partial class MikiRhinoPanel
{
    private readonly MagpieConnectionReader _magpieConnection = new();
    private readonly ProviderCredentialDraftStore _credentialDrafts = new();
    private readonly OAuthTokenStore _oauthTokens;
    private readonly LoopbackOAuthFlow _oauthFlow = new();
    private readonly ProviderAccessCoordinator _credentials;
    private CancellationTokenSource? _oauthLoginCancellation;
    private Task? _oauthLoginTask;
    private long _credentialDraftGeneration;
    private long _authorizationGeneration;

    private void InvalidatePendingAuthorization()
    {
        Interlocked.Increment(ref _authorizationGeneration);
        try { _oauthLoginCancellation?.Cancel(); } catch (ObjectDisposedException) { }
        DiscardCredentialDraft();
    }

    private void DiscardCredentialDraft()
    {
        Interlocked.Increment(ref _credentialDraftGeneration);
        _credentialDrafts.Clear();
    }
    private bool ContainsNativeSecret(string value) => _credentials.GetRedactionValues().Any(value.Contains);

    private static Task OpenExternalUrlAsync(string url)
    {
        var target = ExternalUrlPolicy.Validate(url);
        try { using var process = Process.Start(new ProcessStartInfo(target.AbsoluteUri) { UseShellExecute = true }); }
        catch { throw I18nCatalog.Error("auth.browserFailed"); }
        return Task.CompletedTask;
    }

    private async Task SaveOAuthProfileAsync(SaveOAuthProfileRequest request)
    {
        var profile = new OAuthProviderProfile(request.ProviderId, request.AuthorizationEndpoint, request.TokenEndpoint,
            request.ClientId, request.Scope, request.ProviderId);
        profile.Validate();
        var api = EndpointValidator.ValidateAndNormalize(ProviderKind.OpenAiCompatible, request.ApiBaseUrl ?? "https://api.openai.com/v1", false);
        if (api.Scheme != Uri.UriSchemeHttps) throw I18nCatalog.Error("auth.invalidProfile");
        InvalidatePendingAuthorization();
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = await UiThread.Run(() =>
            {
                RequireIdle();
                return _settings with { OAuthProfile = profile, OAuthApiBaseUrl = api.AbsoluteUri, OAuthEnabled = false };
            }).ConfigureAwait(false);
            // Reconfiguration clears the previous registration, even if the API origin stays unchanged.
            if (_settings.OAuthApiBaseUrl is { } oldApi)
                await _oauthTokens.ClearAsync(BoundEndpoint(ProviderKind.OpenAiCompatible, oldApi, "").ProfileId).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() => _settings = settings).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task LoginOAuthAsync()
    {
        using var lifetime = new CancellationTokenSource();
        WorkspaceSettings settings;
        long generation;
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            settings = await UiThread.Run(() =>
            {
                RequireIdle();
                _oauthLoginCancellation?.Cancel();
                _oauthLoginCancellation = lifetime;
                return _settings;
            }).ConfigureAwait(false);
            generation = Volatile.Read(ref _authorizationGeneration);
            DiscardCredentialDraft();
        }
        finally { _configurationLock.Release(); }
        try
        {
            var profile = settings.OAuthProfile ?? throw I18nCatalog.Error("auth.invalidProfile");
            var api = settings.OAuthApiBaseUrl ?? throw I18nCatalog.Error("auth.invalidProfile");
            await HydrateAsync().ConfigureAwait(false);
            var tokens = await _oauthFlow.LoginAsync(profile, lifetime.Token).ConfigureAwait(false);
            await _configurationLock.WaitAsync(lifetime.Token).ConfigureAwait(false);
            try
            {
                var next = await UiThread.Run(() =>
                {
                    lifetime.Token.ThrowIfCancellationRequested();
                    RequireIdle();
                    if (_disposed || generation != Volatile.Read(ref _authorizationGeneration) || !ReferenceEquals(_settings.OAuthProfile, profile))
                        throw I18nCatalog.Error("auth.profileMismatch");
                    var model = api.TrimEnd('/') == "https://api.openai.com/v1" ? "gpt-4.1" : _settings.Endpoint.ModelId;
                    return _settings with { OAuthEnabled = true, Endpoint = BoundEndpoint(ProviderKind.OpenAiCompatible, api, model) };
                }).ConfigureAwait(false);
                await _oauthTokens.SaveAsync(next.Endpoint.ProfileId, profile, api, tokens, lifetime.Token).ConfigureAwait(false);
                await _settingsStore.SaveAsync(next, lifetime.Token).ConfigureAwait(false);
                await UiThread.Run(() => { _settings = next; _models = []; DiscardCredentialDraft(); }).ConfigureAwait(false);
                await HydrateAsync().ConfigureAwait(false);
            }
            finally { _configurationLock.Release(); }
        }
        finally
        {
            await UiThread.Run(() => { if (ReferenceEquals(_oauthLoginCancellation, lifetime)) _oauthLoginCancellation = null; }).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
    }

    private async Task LogoutOAuthAsync()
    {
        InvalidatePendingAuthorization();
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var settings = await UiThread.Run(() => { RequireIdle(); return _settings; }).ConfigureAwait(false);
            if (settings.OAuthApiBaseUrl is { } api)
                await _oauthTokens.ClearAsync(BoundEndpoint(ProviderKind.OpenAiCompatible, api, "").ProfileId).ConfigureAwait(false);
            // Keep OAuth mode selected: the next request must sign in, never silently reuse an older API key.
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }

    private async Task<(OAuthProfileSummary? Profile, OAuthStatusSummary Status)> OAuthSummaryAsync(WorkspaceSettings settings)
    {
        if (settings.OAuthProfile is not { } profile || settings.OAuthApiBaseUrl is not { } api) return (null, new(false, false, SigningIn: false));
        var status = await _oauthTokens.GetStatusAsync(BoundEndpoint(ProviderKind.OpenAiCompatible, api, "").ProfileId, profile, api).ConfigureAwait(false);
        return (new(profile.Id, profile.AuthorizationEndpoint, profile.TokenEndpoint, profile.ClientId, profile.Scope, api),
            new(true, status.IsLoggedIn, status.AccountLabel, _oauthLoginCancellation is not null));
    }

    private async Task FollowMagpieAsync()
    {
        InvalidatePendingAuthorization();
        await _configurationLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await UiThread.Run(RequireIdle).ConfigureAwait(false);
            var result = await _magpieConnection.ReadAsync().ConfigureAwait(false);
            var connection = result.Connection ?? throw I18nCatalog.Error(result.ErrorKey ?? "magpie.connectionInvalid");
            var probe = await MagpieGatewayDiscovery.ProbeAsync(connection.BaseUrl, apiKey: connection.ApiKey).ConfigureAwait(false);
            if (!probe.Reachable) throw I18nCatalog.Error(probe.ErrorKey ?? "magpie.unreachable");
            var endpoint = BoundEndpoint(ProviderKind.MagpieGateway, connection.BaseUrl, connection.Model);
            await _secrets.DeleteSecretAsync(endpoint.ProfileId).ConfigureAwait(false);
            var settings = await UiThread.Run(() => _settings with { Endpoint = endpoint, MagpieModelSourceFingerprint = null }).ConfigureAwait(false);
            await _settingsStore.SaveAsync(settings).ConfigureAwait(false);
            await UiThread.Run(() => { _settings = settings; DiscardCredentialDraft(); _models = []; }).ConfigureAwait(false);
            await ProbeMagpieGatewayAsync(null, endpoint.BaseUrl, true).ConfigureAwait(false);
            await HydrateAsync().ConfigureAwait(false);
        }
        finally { _configurationLock.Release(); }
    }
}
