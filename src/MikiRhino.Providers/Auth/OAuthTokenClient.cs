using System.Net;
using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Providers.Http;

namespace MikiRhino.Providers.Auth;

internal sealed class OAuthTokenClient : IDisposable
{
    internal const int MaximumResponseBytes = 64 * 1024;
    private readonly HttpClient client;
    private readonly TimeProvider clock;
    private readonly bool allowHttpLoopback;

    internal OAuthTokenClient(TimeProvider? clock = null, bool allowHttpLoopback = false,
        HttpMessageHandler? handler = null)
    {
        this.clock = clock ?? TimeProvider.System;
        this.allowHttpLoopback = allowHttpLoopback;
        client = new HttpClient(handler ?? HardenedHttpClientFactory.CreateHandler(), disposeHandler: true)
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    internal static void ValidateProfile(OAuthProviderProfile profile, bool allowHttpLoopback)
    {
        if (profile is null) throw I18nCatalog.Error("auth.invalidProfile");
        if (!allowHttpLoopback) { profile.Validate(); return; }
        // Only friend-assembly tests can enable HTTP, and only for literal loopback addresses.
        static string SecureForValidation(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) throw I18nCatalog.Error("auth.invalidProfile");
            if (uri.Scheme == Uri.UriSchemeHttps) return value;
            if (uri.Scheme != Uri.UriSchemeHttp || uri.Host != "127.0.0.1")
                throw I18nCatalog.Error("auth.invalidProfile");
            return "https" + value[4..];
        }
        new OAuthProviderProfile(profile.Id, SecureForValidation(profile.AuthorizationEndpoint),
            SecureForValidation(profile.TokenEndpoint), profile.ClientId, profile.Scope, profile.AccountLabel).Validate();
    }

    internal Task<OAuthTokens> ExchangeAsync(OAuthProviderProfile profile, string code,
        string verifier, Uri redirectUri, CancellationToken cancellationToken) => SendAsync(profile,
        new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier,
            ["redirect_uri"] = redirectUri.AbsoluteUri, ["client_id"] = profile.ClientId
        }, null, cancellationToken);

    internal Task<OAuthTokens> RefreshAsync(OAuthProviderProfile profile, string refreshToken,
        CancellationToken cancellationToken) => SendAsync(profile, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["client_id"] = profile.ClientId
        }, refreshToken, cancellationToken);

    private async Task<OAuthTokens> SendAsync(OAuthProviderProfile profile, Dictionary<string, string> form,
        string? previousRefreshToken, CancellationToken cancellationToken)
    {
        ValidateProfile(profile, allowHttpLoopback);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, profile.TokenEndpoint)
            { Content = new FormUrlEncodedContent(form) };
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                deadline.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) throw I18nCatalog.Error("auth.tokenFailed");
            if (response.Content.Headers.ContentLength > MaximumResponseBytes)
                throw I18nCatalog.Error("auth.invalidToken");
            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            using var body = new MemoryStream();
            var buffer = new byte[8192];
            int count;
            while ((count = await stream.ReadAsync(buffer, deadline.Token).ConfigureAwait(false)) != 0)
            {
                if (body.Length + count > MaximumResponseBytes) throw I18nCatalog.Error("auth.invalidToken");
                body.Write(buffer, 0, count);
            }
            using var json = JsonDocument.Parse(body.ToArray(), new JsonDocumentOptions { MaxDepth = 8 });
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Select(p => p.Name)
                .Distinct(StringComparer.Ordinal).Count() != root.EnumerateObject().Count())
                throw I18nCatalog.Error("auth.invalidToken");
            string? Read(string key) => root.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            var access = Read("access_token");
            var refresh = root.TryGetProperty("refresh_token", out _) ? Read("refresh_token") : previousRefreshToken;
            if (!ValidToken(access) || (root.TryGetProperty("refresh_token", out _) && !ValidRefreshToken(refresh)) ||
                !string.Equals(Read("token_type"), "Bearer", StringComparison.OrdinalIgnoreCase) ||
                !root.TryGetProperty("expires_in", out var expiry) || expiry.ValueKind != JsonValueKind.Number ||
                !expiry.TryGetInt64(out var seconds) || seconds <= 0 || seconds > 31_536_000)
                throw I18nCatalog.Error("auth.invalidToken");
            return new OAuthTokens(access!, refresh, clock.GetUtcNow().AddSeconds(seconds),
                profile.AccountLabel, profile.Issuer, OAuthProfileBinding.Fingerprint(profile));
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
            throw I18nCatalog.Error("auth.timeout");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        { throw I18nCatalog.Error("auth.tokenFailed"); }
        catch (JsonException) { throw I18nCatalog.Error("auth.invalidToken"); }
    }

    internal static bool ValidToken(string? value) => !string.IsNullOrEmpty(value) && value.Length <= 16_384 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~' or '+' or '/' or '=');
    internal static bool ValidRefreshToken(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 16_384 &&
        value.All(c => c is >= ' ' and <= '~');

    public void Dispose() => client.Dispose();
}
