using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;

namespace MikiRhino.Providers.Auth;

/// <summary>One-use, loopback Authorization Code flow for a registered public client, using PKCE S256.</summary>
public sealed class LoopbackOAuthFlow : IDisposable
{
    private const string CallbackPath = "/oauth/callback";
    private readonly Func<Uri, CancellationToken, Task> browserOpener;
    private readonly TimeSpan timeout;
    private readonly bool allowHttpLoopback;
    private readonly OAuthTokenClient tokens;
    private readonly CancellationTokenSource lifetime = new();
    private int active;
    private int disposed;

    public LoopbackOAuthFlow(Func<Uri, CancellationToken, Task>? browserOpener = null, TimeSpan? timeout = null)
        : this(browserOpener ?? OpenBrowserAsync, timeout ?? TimeSpan.FromMinutes(3), false) { }

    internal LoopbackOAuthFlow(Func<Uri, CancellationToken, Task> browserOpener, TimeSpan timeout,
        bool allowHttpLoopback, HttpMessageHandler? handler = null, TimeProvider? clock = null)
    {
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(10))
            throw I18nCatalog.Error("auth.invalidProfile");
        this.browserOpener = browserOpener; this.timeout = timeout; this.allowHttpLoopback = allowHttpLoopback;
        tokens = new OAuthTokenClient(clock, allowHttpLoopback, handler);
    }

    public async Task<OAuthTokens> LoginAsync(OAuthProviderProfile profile, CancellationToken cancellationToken = default)
    {
        OAuthTokenClient.ValidateProfile(profile, allowHttpLoopback);
        cancellationToken.ThrowIfCancellationRequested();
        if (Volatile.Read(ref disposed) != 0) throw I18nCatalog.Error("auth.callbackFailed");
        if (Interlocked.CompareExchange(ref active, 1, 0) != 0) throw I18nCatalog.Error("auth.busy");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        deadline.CancelAfter(timeout);
        try
        {
            var verifier = Base64Url(RandomNumberGenerator.GetBytes(64));
            var state = Base64Url(RandomNumberGenerator.GetBytes(32));
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            Uri redirect;
            using (var listener = StartListener(out redirect))
            using (deadline.Token.Register(listener.Close))
            {
                var query = new Dictionary<string, string>
                {
                    ["response_type"] = "code", ["client_id"] = profile.ClientId,
                    ["redirect_uri"] = redirect.AbsoluteUri, ["scope"] = profile.Scope, ["state"] = state,
                    ["code_challenge"] = challenge, ["code_challenge_method"] = "S256"
                };
                var authorizationUri = new UriBuilder(profile.AuthorizationEndpoint)
                { Query = string.Join("&", query.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value))) }.Uri;
                try { await browserOpener(authorizationUri, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch { throw I18nCatalog.Error("auth.browserFailed"); }
                // Cancellation closes the listener, which completes this exact pending accept.
                var context = await listener.GetContextAsync().ConfigureAwait(false);
                try
                {
                    var code = ReadCallback(context.Request, redirect, state);
                    // Accept only this callback, and report success only after its token exchange succeeds.
                    var result = await tokens.ExchangeAsync(profile, code, verifier, redirect, deadline.Token).ConfigureAwait(false);
                    await ReplyAsync(context.Response, true, deadline.Token).ConfigureAwait(false);
                    return result;
                }
                catch
                {
                    await ReplyAsync(context.Response, false, deadline.Token).ConfigureAwait(false);
                    throw;
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
            if (Volatile.Read(ref disposed) != 0) throw new OperationCanceledException();
            throw I18nCatalog.Error("auth.timeout");
        }
        catch (Exception error) when (error is HttpListenerException or ObjectDisposedException or SocketException)
        {
            if (cancellationToken.IsCancellationRequested) throw new OperationCanceledException(cancellationToken);
            if (Volatile.Read(ref disposed) != 0) throw new OperationCanceledException();
            throw I18nCatalog.Error(deadline.IsCancellationRequested ? "auth.timeout" : "auth.callbackFailed");
        }
        finally { Volatile.Write(ref active, 0); }
    }

    private static HttpListener StartListener(out Uri redirect)
    {
        // HttpListener cannot select port zero. Reserve an ephemeral loopback port, then retry a lost bind race.
        for (var attempt = 0; attempt < 8; attempt++)
        {
            using var reservation = new TcpListener(IPAddress.Loopback, 0);
            reservation.Start();
            var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
            reservation.Stop();
            var listener = new HttpListener { IgnoreWriteExceptions = true };
            // A slash-terminated parent prefix receives the exact, non-slash callback path.
            listener.Prefixes.Add($"http://127.0.0.1:{port}/oauth/");
            try
            {
                listener.Start();
                redirect = new Uri($"http://127.0.0.1:{port}{CallbackPath}");
                return listener;
            }
            catch (HttpListenerException) { listener.Close(); }
        }
        throw I18nCatalog.Error("auth.callbackFailed");
    }

    private static string ReadCallback(HttpListenerRequest request, Uri redirect, string state)
    {
        var rawUrl = request.RawUrl;
        if (request.HttpMethod != "GET" || request.HasEntityBody || rawUrl is null || rawUrl.Length > 8192 ||
            rawUrl.Split('?')[0] != CallbackPath || request.Url?.Host != "127.0.0.1" ||
            request.Url.Port != redirect.Port || request.Headers["Host"] != redirect.Authority ||
            request.RemoteEndPoint is null || !IPAddress.IsLoopback(request.RemoteEndPoint.Address))
            throw I18nCatalog.Error("auth.callbackFailed");
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in request.Url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0].Replace('+', ' '));
            var value = parts.Length == 2 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "";
            if (!parameters.TryAdd(key, value)) throw I18nCatalog.Error("auth.callbackFailed");
        }
        if (!parameters.TryGetValue("state", out var received) || received.Length != state.Length ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(received), Encoding.UTF8.GetBytes(state)))
            throw I18nCatalog.Error("auth.stateMismatch");
        if (parameters.ContainsKey("error")) throw I18nCatalog.Error("auth.denied");
        if (!parameters.TryGetValue("code", out var code) || string.IsNullOrWhiteSpace(code) ||
            code.Length > 4096 || code.Any(char.IsControl)) throw I18nCatalog.Error("auth.callbackFailed");
        return code;
    }

    private static async Task ReplyAsync(HttpListenerResponse response, bool success, CancellationToken cancellationToken)
    {
        // These pages never interpolate query parameters, provider text, codes, or tokens.
        var html = success
            ? "<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><title>MikiRhino</title><p>Sign-in successful. Please return to Rhino.</p><p lang=\"zh-CN\">登录成功，请返回 Rhino。</p></html>"
            : "<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><title>MikiRhino</title><p>Sign-in could not be completed. Close this tab and retry in MikiRhino.</p><p lang=\"zh-CN\">无法完成登录。请关闭此标签页并在 MikiRhino 中重试。</p></html>";
        try
        {
            var body = Encoding.UTF8.GetBytes(html);
            response.StatusCode = success ? 200 : 400;
            response.ContentType = "text/html; charset=utf-8";
            response.Headers["Cache-Control"] = "no-store";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.Headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.ContentLength64 = body.Length;
            await response.OutputStream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or HttpListenerException or ObjectDisposedException) { }
        finally { response.Close(); }
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static Task OpenBrowserAsync(Uri uri, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0) throw I18nCatalog.Error("auth.browserFailed");
        using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        tokens.Dispose();
        lifetime.Dispose();
    }
}
