using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Providers.Auth;

namespace MikiRhino.Providers.Tests;

public sealed class LoopbackOAuthFlowTests
{
    [Fact]
    public async Task Login_UsesRandomPkceS256_ExchangesOnce_AndReturnsNoUnverifiedIdentity()
    {
        await using var server = new OAuthTestServer();
        using var flow = new LoopbackOAuthFlow(server.OpenBrowserAsync, TimeSpan.FromSeconds(5), true);
        var result = await flow.LoginAsync(server.Profile);
        Assert.True(server.PkceVerified);
        Assert.Equal(1, server.TokenRequests);
        Assert.Equal("code", server.Authorization["response_type"]);
        Assert.Equal(43, server.Authorization["state"].Length);
        Assert.InRange(server.LastGrant["code_verifier"].Length, 43, 128);
        Assert.Equal(OAuthTestServer.Access, result.AccessToken);
        Assert.Equal(OAuthTestServer.Refresh, result.RefreshToken);
        Assert.Equal("Configured account", result.AccountLabel);
        Assert.Equal(new Uri(server.Profile.AuthorizationEndpoint).GetLeftPart(UriPartial.Authority), result.Issuer);
        var redirect = new Uri(server.Authorization["redirect_uri"]);
        Assert.Equal("127.0.0.1", redirect.Host);
        Assert.Equal("/oauth/callback", redirect.AbsolutePath);
        using var page = await server.BrowserResponse!;
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Sign-in successful. Please return to Rhino.", html);
        Assert.Contains("登录成功，请返回 Rhino。", html);
        Assert.DoesNotContain(OAuthTestServer.Code, html);
        Assert.DoesNotContain(OAuthTestServer.Access, JsonSerializer.Serialize(result));
        Assert.DoesNotContain(OAuthTestServer.Refresh, result.ToString());
        Assert.Equal("no-store", page.Headers.CacheControl!.ToString());
        Assert.Contains("default-src 'none'", page.Headers.GetValues("Content-Security-Policy").Single());
        AssertPortReleased(redirect.Port);
        await AssertCallbackCannotBeReplayedAsync(redirect, server.Authorization["state"]);
        Assert.Equal(1, server.TokenRequests);
        var firstState = server.Authorization["state"];
        var firstChallenge = server.Authorization["code_challenge"];
        await flow.LoginAsync(server.Profile);
        Assert.NotEqual(firstState, server.Authorization["state"]);
        Assert.NotEqual(firstChallenge, server.Authorization["code_challenge"]);
    }

    [Fact]
    public async Task WrongState_ConsumesCallbackWithoutExchanging_AndDoesNotReflectProviderText()
    {
        await using var server = new OAuthTestServer { StateOverride = "<script>private-state</script>" };
        using var flow = new LoopbackOAuthFlow(server.OpenBrowserAsync, TimeSpan.FromSeconds(5), true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.LoginAsync(server.Profile));
        Assert.Equal("auth.stateMismatch", error.Data["i18nKey"]);
        Assert.Equal(0, server.TokenRequests);
        using var page = await server.BrowserResponse!;
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        Assert.DoesNotContain("private-state", html + error);
        Assert.DoesNotContain(OAuthTestServer.Code, html + error);
        AssertPortReleased(new Uri(server.Authorization["redirect_uri"]).Port);
    }

    [Theory]
    [InlineData("https://user:password@issuer.example/authorize")]
    [InlineData("https://issuer.example/authorize?redirect_uri=https://attacker.example")]
    [InlineData("https://issuer.example/authorize#fragment")]
    [InlineData("https://issuer.example\\attacker.example/authorize")]
    [InlineData("http://127.0.0.1:19000/authorize")]
    [InlineData("http://issuer.example/authorize")]
    [InlineData("file:///tmp/authorize")]
    [InlineData("javascript:alert(1)")]
    [InlineData("https://issuer.example/authorize\n")]
    public async Task Production_RejectsUnsafeAuthorizationEndpointsBeforeOpeningBrowser(string endpoint)
    {
        var opened = false;
        using var flow = new LoopbackOAuthFlow((_, _) => { opened = true; return Task.CompletedTask; });
        var profile = new OAuthProviderProfile("id", endpoint, "https://issuer.example/token", "client");
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.LoginAsync(profile));
        Assert.Equal("auth.invalidProfile", error.Data["i18nKey"]);
        Assert.False(opened);
        Assert.DoesNotContain(endpoint, error.ToString());
    }

    [Fact]
    public void Profile_RejectsUnsafeTokenEndpoint_AndNeverSerializesDerivedIssuer()
    {
        var profile = new OAuthProviderProfile("id", "https://issuer.example/authorize", "http://127.0.0.1/token", "client");
        Assert.Throws<InvalidOperationException>(profile.Validate);
        Assert.DoesNotContain("Issuer", JsonSerializer.Serialize(profile));
        Assert.Equal("OAuthProviderProfile", profile.ToString());
    }

    [Theory]
    [InlineData("duplicate-state")]
    [InlineData("duplicate-code")]
    [InlineData("nested-path")]
    [InlineData("trailing-slash")]
    [InlineData("post")]
    [InlineData("missing-code")]
    [InlineData("provider-error")]
    public async Task InvalidCallback_IsSingleUse_AndNeverExchanges(string attack)
    {
        await using var server = new OAuthTestServer();
        var opened = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var flow = new LoopbackOAuthFlow((uri, _) => { opened.SetResult(uri); return Task.CompletedTask; },
            TimeSpan.FromSeconds(5), true);
        var login = flow.LoginAsync(server.Profile);
        var query = OAuthTestServer.Query((await opened.Task.WaitAsync(TimeSpan.FromSeconds(5))).Query);
        var redirect = new Uri(query["redirect_uri"]);
        var path = attack switch { "nested-path" => "/nested", "trailing-slash" => "/", _ => "" };
        var callbackQuery = "?state=" + query["state"] + "&code=" + OAuthTestServer.Code;
        if (attack == "duplicate-state") callbackQuery += "&state=" + query["state"];
        if (attack == "duplicate-code") callbackQuery += "&code=duplicate-private-code";
        if (attack == "missing-code") callbackQuery = "?state=" + query["state"];
        if (attack == "provider-error") callbackQuery += "&error=access_denied&error_description=private-provider-response";
        using var browser = Browser();
        using var request = new HttpRequestMessage(attack == "post" ? HttpMethod.Post : HttpMethod.Get, redirect + path + callbackQuery);
        using var page = await browser.SendAsync(request);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => login);
        Assert.Equal(0, server.TokenRequests);
        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.DoesNotContain(OAuthTestServer.Code, html + error);
        Assert.DoesNotContain("private-provider-response", html + error);
        Assert.DoesNotContain("duplicate-private-code", html + error);
        AssertPortReleased(redirect.Port);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrTimeout_ClosesListenerAndReleasesPort(bool cancel)
    {
        var opened = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var flow = new LoopbackOAuthFlow((uri, _) => { opened.SetResult(uri); return Task.CompletedTask; },
            cancel ? TimeSpan.FromSeconds(5) : TimeSpan.FromMilliseconds(300));
        using var cancellation = new CancellationTokenSource();
        var login = flow.LoginAsync(ProductionProfile(), cancellation.Token);
        var query = OAuthTestServer.Query((await opened.Task.WaitAsync(TimeSpan.FromSeconds(5))).Query);
        if (cancel)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login);
        }
        else
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => login);
            Assert.Equal("auth.timeout", error.Data["i18nKey"]);
        }
        AssertPortReleased(new Uri(query["redirect_uri"]).Port);
    }

    [Fact]
    public async Task BrowserFailure_IsSanitizedAndReleasesListener()
    {
        Uri? opened = null;
        using var flow = new LoopbackOAuthFlow((uri, _) =>
        {
            opened = uri;
            throw new InvalidOperationException("private-browser-error " + uri);
        });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.LoginAsync(ProductionProfile()));
        Assert.Equal("auth.browserFailed", error.Data["i18nKey"]);
        Assert.DoesNotContain("private-browser-error", error.ToString());
        Assert.DoesNotContain("state=", error.ToString());
        AssertPortReleased(new Uri(OAuthTestServer.Query(opened!.Query)["redirect_uri"]).Port);
    }

    [Fact]
    public async Task Dispose_CancelsPendingCallbackAndReleasesPort()
    {
        var opened = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var flow = new LoopbackOAuthFlow((uri, _) => { opened.SetResult(uri); return Task.CompletedTask; });
        var login = flow.LoginAsync(ProductionProfile());
        var query = OAuthTestServer.Query((await opened.Task.WaitAsync(TimeSpan.FromSeconds(5))).Query);
        flow.Dispose();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => login);
        AssertPortReleased(new Uri(query["redirect_uri"]).Port);
        flow.Dispose();
    }

    [Theory]
    [InlineData("{\"access_token\":\"access-token-private\",\"token_type\":\"MAC\",\"expires_in\":3600}")]
    [InlineData("{\"access_token\":\"access-token-private\",\"token_type\":\"Bearer\",\"expires_in\":0}")]
    [InlineData("{\"access_token\":\"access-token-private\",\"token_type\":\"Bearer\",\"expires_in\":-1}")]
    [InlineData("{\"access_token\":\"access-token-private\",\"token_type\":\"Bearer\",\"expires_in\":\"3600\"}")]
    [InlineData("{\"access_token\":\"access-token-private\",\"access_token\":\"duplicate\",\"token_type\":\"Bearer\",\"expires_in\":3600}")]
    [InlineData("{\"access_token\":\"access-token-private\",\"token_type\":\"Bearer\",\"expires_in\":31536001}")]
    [InlineData("not-json-private-response")]
    public async Task InvalidTokenResponses_AreRejectedWithoutSecretLeakage(string tokenBody)
    {
        await using var server = new OAuthTestServer { TokenBody = tokenBody };
        using var flow = new LoopbackOAuthFlow(server.OpenBrowserAsync, TimeSpan.FromSeconds(5), true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.LoginAsync(server.Profile));
        Assert.Equal("auth.invalidToken", error.Data["i18nKey"]);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(OAuthTestServer.Access, error.ToString());
        Assert.DoesNotContain(OAuthTestServer.Code, error.ToString());
        Assert.DoesNotContain("not-json-private-response", error.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedTokenResponse_IsBounded(bool chunked)
    {
        await using var server = new OAuthTestServer { TokenBody = new string('x', 65_537), ChunkedResponse = chunked };
        using var flow = new LoopbackOAuthFlow(server.OpenBrowserAsync, TimeSpan.FromSeconds(5), true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.LoginAsync(server.Profile));
        Assert.Equal("auth.invalidToken", error.Data["i18nKey"]);
    }

    [Fact]
    public async Task TokenRedirect_IsRejectedWithoutFollowingOrReadingErrorBody()
    {
        await using var server = new OAuthTestServer { TokenStatus = HttpStatusCode.Redirect,
            TokenBody = "private-error-body access-token-private authorization-code-private", RedirectTokenResponse = true };
        using var flow = new LoopbackOAuthFlow(server.OpenBrowserAsync, TimeSpan.FromSeconds(5), true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.LoginAsync(server.Profile));
        Assert.Equal("auth.tokenFailed", error.Data["i18nKey"]);
        Assert.Equal(1, server.TokenRequests);
        Assert.Equal(0, server.RedirectRequests);
        Assert.DoesNotContain("private-error-body", error.ToString());
        Assert.DoesNotContain(OAuthTestServer.Access, error.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "private-token-error", "auth.tokenFailed")]
    [InlineData(HttpStatusCode.OK, "invalid-token-response", "auth.invalidToken")]
    public async Task TokenExchangeFailure_ShowsFailurePageAndReleasesSingleUseCallback(
        HttpStatusCode status, string body, string errorKey)
    {
        await using var server = new OAuthTestServer { TokenStatus = status, TokenBody = body };
        using var flow = new LoopbackOAuthFlow(server.OpenBrowserAsync, TimeSpan.FromSeconds(5), true);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => flow.LoginAsync(server.Profile));
        Assert.Equal(errorKey, error.Data["i18nKey"]);
        Assert.Equal(1, server.TokenRequests);
        using var page = await server.BrowserResponse!;
        var html = await page.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        Assert.Contains("Sign-in could not be completed", html);
        Assert.DoesNotContain("Sign-in successful", html);
        Assert.DoesNotContain(body, html + error);
        Assert.DoesNotContain(OAuthTestServer.Code, html);
        var redirect = new Uri(server.Authorization["redirect_uri"]);
        AssertPortReleased(redirect.Port);
        await AssertCallbackCannotBeReplayedAsync(redirect, server.Authorization["state"]);
        Assert.Equal(1, server.TokenRequests);
    }

    private static OAuthProviderProfile ProductionProfile() => new("provider", "https://issuer.example/authorize",
        "https://issuer.example/token", "registered-client");
    private static HttpClient Browser() => new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(2) };
    private static async Task AssertCallbackCannotBeReplayedAsync(Uri redirect, string state)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var replay = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false, UseCookies = false, AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.Zero, PooledConnectionIdleTimeout = TimeSpan.Zero
        }) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Get, redirect + "?code=replay&state=" + Uri.EscapeDataString(state))
        { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
        request.Headers.ConnectionClose = true;
        try
        {
            using var response = await replay.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
            Assert.False(response.IsSuccessStatusCode, "A disposed callback must not accept a replay.");
        }
        catch (HttpRequestException) { }
        // Windows may leave the fresh connection pending instead of immediately refusing it.
        // Only this explicit deadline is accepted; callers also prove port release and one exchange.
        catch (OperationCanceledException) when (deadline.IsCancellationRequested) { }
    }
    private static void AssertPortReleased(int port)
    {
        using var check = new TcpListener(IPAddress.Loopback, port);
        check.Start();
        check.Stop();
    }
}
