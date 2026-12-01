using System.Net;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Auth;

namespace MikiRhino.Providers.Tests;

public sealed class OAuthTokenStoreTests
{
    private const string ApiBase = "https://api.example/v1";

    [Fact]
    public async Task ProtectedEnvelope_RoundTripsAcrossInstances_WhileStatusAndTokensHideSecrets()
    {
        var secrets = new RecordingSecrets();
        var clock = new ManualClock();
        var profile = Profile();
        using (var store = new OAuthTokenStore(secrets, clock))
            await store.SaveAsync("endpoint-1", profile, ApiBase, Tokens(profile, clock));
        Assert.StartsWith("oauth-v1-", secrets.LastKey);
        Assert.DoesNotContain("endpoint-1", secrets.LastKey);
        Assert.Contains(OAuthTestServer.Access, secrets.Value);
        Assert.Contains(OAuthTestServer.Refresh, secrets.Value);
        using var reopened = new OAuthTokenStore(secrets, clock);
        Assert.Equal(OAuthTestServer.Access, await reopened.GetValidAccessTokenAsync("endpoint-1", profile, ApiBase));
        var status = await reopened.GetStatusAsync("endpoint-1", profile, ApiBase);
        Assert.True(status.IsLoggedIn);
        Assert.Equal("Configured account", status.AccountLabel);
        Assert.DoesNotContain(OAuthTestServer.Access, JsonSerializer.Serialize(status) + status);
        Assert.DoesNotContain(OAuthTestServer.Refresh, JsonSerializer.Serialize(Tokens(profile, clock)));
        await reopened.ClearAsync("endpoint-1");
        Assert.False((await reopened.GetStatusAsync("endpoint-1", profile, ApiBase)).IsLoggedIn);
        Assert.Null(await reopened.GetValidAccessTokenAsync("endpoint-1", profile, ApiBase));
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("authorization")]
    [InlineData("token")]
    [InlineData("client")]
    [InlineData("scope")]
    [InlineData("account")]
    [InlineData("api-origin")]
    [InlineData("api-path")]
    [InlineData("endpoint-profile")]
    public async Task Credentials_AreBoundToCompleteProfileAndApiAudience(string change)
    {
        var secrets = new InMemorySecretStore();
        var clock = new ManualClock();
        var profile = Profile();
        using var store = new OAuthTokenStore(secrets, clock);
        await store.SaveAsync("endpoint", profile, ApiBase, Tokens(profile, clock));
        var changed = new OAuthProviderProfile(change == "provider" ? "other" : profile.Id,
            change == "authorization" ? "https://other.example/authorize" : profile.AuthorizationEndpoint,
            change == "token" ? "https://other.example/token" : profile.TokenEndpoint,
            change == "client" ? "other-client" : profile.ClientId,
            change == "scope" ? "different" : profile.Scope,
            change == "account" ? "Different account" : profile.AccountLabel);
        var api = change switch { "api-origin" => "https://other-api.example/v1", "api-path" => "https://api.example/v2", _ => ApiBase };
        var key = change == "endpoint-profile" ? "other-endpoint" : "endpoint";
        Assert.Null(await store.GetValidAccessTokenAsync(key, changed, api));
        Assert.False((await store.GetStatusAsync(key, changed, api)).IsLoggedIn);
        Assert.Equal(OAuthTestServer.Access, await store.GetValidAccessTokenAsync("endpoint", profile, ApiBase));
    }

    [Theory]
    [InlineData("provider")]
    [InlineData("authorization")]
    [InlineData("token")]
    [InlineData("client")]
    [InlineData("scope")]
    public async Task AcquisitionBinding_RejectsSavingTokensUnderAnotherProfileWithSameIssuerAndLabel(string change)
    {
        await using var server = new OAuthTestServer();
        using var flow = new LoopbackOAuthFlow(server.OpenBrowserAsync, TimeSpan.FromSeconds(5), true);
        var tokens = await flow.LoginAsync(server.Profile);
        var profile = server.Profile;
        var changed = new OAuthProviderProfile(change == "provider" ? "another-provider" : profile.Id,
            profile.AuthorizationEndpoint + (change == "authorization" ? "-other" : ""),
            profile.TokenEndpoint + (change == "token" ? "-other" : ""),
            change == "client" ? "another-client" : profile.ClientId,
            change == "scope" ? "another-scope" : profile.Scope, profile.AccountLabel);
        Assert.Equal(profile.Issuer, changed.Issuer);
        Assert.Equal(profile.AccountLabel, changed.AccountLabel);
        var secrets = new RecordingSecrets();
        using var store = new OAuthTokenStore(secrets, null, true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("endpoint", changed, ApiBase, tokens));
        Assert.Equal("auth.invalidToken", error.Data["i18nKey"]);
        Assert.Null(secrets.Value);
        Assert.DoesNotContain(OAuthTestServer.Access, error.ToString());
        Assert.DoesNotContain(OAuthTestServer.Refresh, error.ToString());
        Assert.DoesNotContain(OAuthProfileBinding.Fingerprint(profile), JsonSerializer.Serialize(tokens));
        await store.SaveAsync("endpoint", profile, ApiBase, tokens);
        Assert.Equal(OAuthTestServer.Access, await store.GetValidAccessTokenAsync("endpoint", profile, ApiBase));
    }

    [Fact]
    public async Task ProtectedEnvelope_RejectsChangedAcquisitionBinding()
    {
        var profile = Profile();
        var secrets = new RecordingSecrets();
        using var store = new OAuthTokenStore(secrets);
        await store.SaveAsync("endpoint", profile, ApiBase, Tokens(profile, TimeProvider.System));
        var acquisition = OAuthProfileBinding.Fingerprint(profile);
        Assert.Contains(acquisition, secrets.Value);
        secrets.Value = secrets.Value!.Replace(acquisition, new string('0', 64), StringComparison.Ordinal);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetValidAccessTokenAsync("endpoint", profile, ApiBase));
        Assert.Equal("auth.storageFailed", error.Data["i18nKey"]);
        Assert.DoesNotContain(OAuthTestServer.Access, error.ToString());
    }

    [Fact]
    public async Task RefreshesWithinSixtySeconds_RotatesRefreshToken_AndSerializesConcurrentRequests()
    {
        await using var server = new OAuthTestServer { TokenBody = OAuthTestServer.TokenJson("new-access", "rotated-refresh") };
        var secrets = new RecordingSecrets();
        var clock = new ManualClock();
        using var store = new OAuthTokenStore(secrets, clock, true);
        await store.SaveAsync("endpoint", server.Profile, ApiBase, Tokens(server.Profile, clock, 61));
        Assert.Equal(OAuthTestServer.Access, await store.GetValidAccessTokenAsync("endpoint", server.Profile, ApiBase));
        Assert.Equal(0, server.TokenRequests);
        clock.Advance(TimeSpan.FromSeconds(1));
        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => store.GetValidAccessTokenAsync("endpoint", server.Profile, ApiBase)));
        Assert.All(results, token => Assert.Equal("new-access", token));
        Assert.Equal(1, server.TokenRequests);
        Assert.Equal("refresh_token", server.LastGrant["grant_type"]);
        Assert.Equal(OAuthTestServer.Refresh, server.LastGrant["refresh_token"]);
        Assert.Equal(server.Profile.ClientId, server.LastGrant["client_id"]);
        Assert.DoesNotContain("client_secret", server.LastGrant.Keys);
        Assert.Contains("rotated-refresh", secrets.Value);
        Assert.DoesNotContain(OAuthTestServer.Refresh, secrets.Value);
        clock.Advance(TimeSpan.FromSeconds(3540));
        await store.GetValidAccessTokenAsync("endpoint", server.Profile, ApiBase);
        Assert.Equal("rotated-refresh", server.LastGrant["refresh_token"]);
        Assert.Equal(2, server.TokenRequests);
    }

    [Fact]
    public async Task RefreshWithoutReplacement_PreservesOriginalRefreshToken()
    {
        await using var server = new OAuthTestServer { TokenBody =
            "{\"access_token\":\"new-access\",\"token_type\":\"Bearer\",\"expires_in\":3600}" };
        var secrets = new RecordingSecrets();
        var clock = new ManualClock();
        using var store = new OAuthTokenStore(secrets, clock, true);
        await store.SaveAsync("endpoint", server.Profile, ApiBase, Tokens(server.Profile, clock, 30));
        Assert.Equal("new-access", await store.GetValidAccessTokenAsync("endpoint", server.Profile, ApiBase));
        Assert.Contains(OAuthTestServer.Refresh, secrets.Value);
    }

    [Fact]
    public async Task Logout_WaitsForConcurrentRefreshThenDeletes_WithoutTokenResurrection()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new OAuthTestServer { BeforeTokenResponse = () => release.Task };
        var secrets = new RecordingSecrets();
        var clock = new ManualClock();
        using var store = new OAuthTokenStore(secrets, clock, true);
        await store.SaveAsync("endpoint", server.Profile, ApiBase, Tokens(server.Profile, clock, 30));
        var refreshing = store.GetValidAccessTokenAsync("endpoint", server.Profile, ApiBase);
        await server.TokenArrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var logout = store.ClearAsync("endpoint");
        Assert.False(logout.IsCompleted);
        release.SetResult();
        await refreshing;
        await logout;
        Assert.Null(secrets.Value);
        Assert.False((await store.GetStatusAsync("endpoint", server.Profile, ApiBase)).IsLoggedIn);
        Assert.Null(await store.GetValidAccessTokenAsync("endpoint", server.Profile, ApiBase));
        Assert.Equal(1, server.TokenRequests);
    }

    [Fact]
    public async Task FailedRefresh_NeverOverwritesTokens_OrReturnsAnExpiredCredential()
    {
        await using var server = new OAuthTestServer { TokenStatus = HttpStatusCode.BadRequest,
            TokenBody = "private-response " + OAuthTestServer.Refresh };
        var secrets = new RecordingSecrets();
        var clock = new ManualClock();
        using var store = new OAuthTokenStore(secrets, clock, true);
        await store.SaveAsync("endpoint", server.Profile, ApiBase, Tokens(server.Profile, clock, 30));
        var original = secrets.Value;
        clock.Advance(TimeSpan.FromMinutes(2));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetValidAccessTokenAsync("endpoint", server.Profile, ApiBase));
        Assert.Equal("auth.tokenFailed", error.Data["i18nKey"]);
        Assert.Equal(original, secrets.Value);
        Assert.DoesNotContain("private-response", error.ToString());
        Assert.DoesNotContain(OAuthTestServer.Refresh, error.ToString());
        Assert.DoesNotContain(OAuthTestServer.Access, error.ToString());
    }

    [Fact]
    public async Task CancelledRefresh_ReleasesGate_AndAllowsLogout()
    {
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new CancellationHandler(arrived);
        var secrets = new InMemorySecretStore();
        var clock = new ManualClock();
        var profile = Profile();
        using var store = new OAuthTokenStore(secrets, clock, false, handler);
        await store.SaveAsync("endpoint", profile, ApiBase, Tokens(profile, clock, 30));
        using var cancellation = new CancellationTokenSource();
        var refresh = store.GetValidAccessTokenAsync("endpoint", profile, ApiBase, cancellation.Token);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
        await store.ClearAsync("endpoint").WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False((await store.GetStatusAsync("endpoint", profile, ApiBase)).IsLoggedIn);
    }

    [Fact]
    public async Task CorruptProtectedStorage_IsSanitized()
    {
        var secrets = new RecordingSecrets { Value = "malformed-private-storage " + OAuthTestServer.Access };
        using var store = new OAuthTokenStore(secrets);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetStatusAsync("endpoint", Profile(), ApiBase));
        Assert.Equal("auth.storageFailed", error.Data["i18nKey"]);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(OAuthTestServer.Access, error.ToString());
        Assert.DoesNotContain("malformed-private-storage", error.ToString());
    }

    [Fact]
    public async Task SecretStoreExceptions_AreSanitizedForEveryOperation()
    {
        using var store = new OAuthTokenStore(new ThrowingSecrets());
        var profile = Profile();
        var errors = new[]
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("endpoint", profile, ApiBase, Tokens(profile, new ManualClock()))),
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetStatusAsync("endpoint", profile, ApiBase)),
            await Assert.ThrowsAsync<InvalidOperationException>(() => store.ClearAsync("endpoint"))
        };
        foreach (var error in errors)
        {
            Assert.Equal("auth.storageFailed", error.Data["i18nKey"]);
            Assert.DoesNotContain("private-storage-error", error.ToString());
            Assert.Null(error.InnerException);
        }
    }

    [Fact]
    public async Task ExpiredNonRefreshableToken_IsUnavailable_AndInvalidExpiryIsNeverSaved()
    {
        var clock = new ManualClock();
        var profile = Profile();
        using var store = new OAuthTokenStore(new InMemorySecretStore(), clock);
        var tokens = new OAuthTokens(OAuthTestServer.Access, null, clock.GetUtcNow().AddSeconds(30), profile.AccountLabel, profile.Issuer, OAuthProfileBinding.Fingerprint(profile));
        await store.SaveAsync("endpoint", profile, ApiBase, tokens);
        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Null(await store.GetValidAccessTokenAsync("endpoint", profile, ApiBase));
        Assert.False((await store.GetStatusAsync("endpoint", profile, ApiBase)).IsLoggedIn);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("endpoint", profile, ApiBase, tokens));
        Assert.Equal("auth.invalidToken", error.Data["i18nKey"]);
    }

    private static OAuthProviderProfile Profile() => new("provider", "https://issuer.example/authorize",
        "https://issuer.example/token", "client", "scope offline_access", "Configured account");
    private static OAuthTokens Tokens(OAuthProviderProfile profile, TimeProvider clock, int seconds = 3600) =>
        new(OAuthTestServer.Access, OAuthTestServer.Refresh, clock.GetUtcNow().AddSeconds(seconds), profile.AccountLabel, profile.Issuer, OAuthProfileBinding.Fingerprint(profile));

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(TimeSpan amount) => now += amount;
    }
    private sealed class RecordingSecrets : ISecretStore
    {
        internal string? Value { get; set; }
        internal string? LastKey { get; private set; }
        public Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default) => Task.FromResult(Value);
        public Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default)
        { LastKey = profileKey; Value = secret; return Task.CompletedTask; }
        public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default)
        { Value = null; return Task.CompletedTask; }
    }
    private sealed class ThrowingSecrets : ISecretStore
    {
        public Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("private-storage-error");
        public Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("private-storage-error " + secret);
        public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("private-storage-error");
    }
    private sealed class CancellationHandler(TaskCompletionSource arrived) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            arrived.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Unreachable");
        }
    }
}
