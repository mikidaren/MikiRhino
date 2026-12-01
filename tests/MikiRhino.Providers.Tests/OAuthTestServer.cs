using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Core.Configuration;

namespace MikiRhino.Providers.Tests;

internal sealed class OAuthTestServer : IAsyncDisposable
{
    private readonly HttpListener listener = new();
    private readonly CancellationTokenSource stop = new();
    private readonly HttpClient browser = new(new HttpClientHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(5) };
    private readonly Task worker;
    internal const string Code = "authorization-code-private";
    internal const string Access = "access-token-private";
    internal const string Refresh = "refresh-token-private";
    internal OAuthProviderProfile Profile { get; }
    internal Dictionary<string, string> Authorization { get; private set; } = [];
    internal Dictionary<string, string> LastGrant { get; private set; } = [];
    internal string TokenBody { get; set; } = TokenJson(Access, Refresh);
    internal HttpStatusCode TokenStatus { get; set; } = HttpStatusCode.OK;
    internal bool RedirectTokenResponse { get; set; }
    internal bool ChunkedResponse { get; set; }
    internal int RedirectRequests { get; private set; }
    internal Func<Task>? BeforeTokenResponse { get; set; }
    internal string? StateOverride { get; set; }
    internal int TokenRequests { get; private set; }
    internal bool PkceVerified { get; private set; }
    internal Task<HttpResponseMessage>? BrowserResponse { get; private set; }
    internal TaskCompletionSource TokenArrived { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    internal OAuthTestServer()
    {
        using var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        var origin = $"http://127.0.0.1:{port}";
        listener.Prefixes.Add(origin + "/");
        listener.Start();
        Profile = new OAuthProviderProfile("test-provider", origin + "/authorize", origin + "/token",
            "registered-public-client", "model.read offline_access", "Configured account");
        worker = RunAsync();
    }

    internal Task OpenBrowserAsync(Uri uri, CancellationToken cancellationToken)
    {
        BrowserResponse = browser.GetAsync(uri, cancellationToken);
        return Task.CompletedTask;
    }

    internal static string TokenJson(string access, string? refresh, int expiresIn = 3600) =>
        JsonSerializer.Serialize(new { access_token = access, refresh_token = refresh, token_type = "Bearer", expires_in = expiresIn });

    internal static Dictionary<string, string> Query(string value) => value.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair => pair.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0].Replace('+', ' ')),
            p => p.Length == 2 ? Uri.UnescapeDataString(p[1].Replace('+', ' ')) : "", StringComparer.Ordinal);

    private async Task RunAsync()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var context = await listener.GetContextAsync().WaitAsync(stop.Token);
                if (context.Request.Url!.AbsolutePath == "/authorize")
                {
                    Authorization = Query(context.Request.Url.Query);
                    context.Response.StatusCode = 302;
                    context.Response.RedirectLocation = Authorization["redirect_uri"] + "?code=" + Code + "&state=" +
                        Uri.EscapeDataString(StateOverride ?? Authorization["state"]);
                    context.Response.Close();
                    continue;
                }
                if (context.Request.Url.AbsolutePath.EndsWith("/redirected", StringComparison.Ordinal))
                {
                    RedirectRequests++;
                    context.Response.StatusCode = 400;
                    context.Response.Close();
                    continue;
                }
                using var reader = new StreamReader(context.Request.InputStream);
                LastGrant = Query(await reader.ReadToEndAsync(stop.Token));
                TokenRequests++;
                TokenArrived.TrySetResult();
                if (LastGrant["grant_type"] == "authorization_code")
                {
                    var hash = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(LastGrant["code_verifier"])))
                        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
                    PkceVerified = LastGrant["code"] == Code && hash == Authorization["code_challenge"] &&
                        LastGrant["redirect_uri"] == Authorization["redirect_uri"] &&
                        Authorization["code_challenge_method"] == "S256" && LastGrant["client_id"] == Profile.ClientId;
                    if (!PkceVerified) throw new InvalidOperationException("The mock server rejected PKCE.");
                }
                if (BeforeTokenResponse is not null) await BeforeTokenResponse();
                context.Response.StatusCode = (int)TokenStatus;
                if (RedirectTokenResponse) context.Response.RedirectLocation = Profile.TokenEndpoint + "/redirected";
                context.Response.ContentType = "application/json";
                var body = Encoding.UTF8.GetBytes(TokenBody);
                if (ChunkedResponse) context.Response.SendChunked = true;
                else context.Response.ContentLength64 = body.Length;
                await context.Response.OutputStream.WriteAsync(body, stop.Token);
                context.Response.Close();
            }
        }
        catch (Exception error) when (stop.IsCancellationRequested && error is OperationCanceledException or HttpListenerException or ObjectDisposedException) { }
    }

    public async ValueTask DisposeAsync()
    {
        stop.Cancel(); listener.Close(); browser.Dispose();
        try { await worker; }
        finally { stop.Dispose(); }
    }
}
