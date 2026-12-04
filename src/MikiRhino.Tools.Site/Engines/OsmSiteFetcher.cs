using System.Net;
using System.IO.Compression;
using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

/// <summary>Call only after the host's active safety policy authorizes the request. This class performs no document writes.</summary>
public sealed class OsmSiteFetcher : IDisposable
{
    private readonly HttpClient _client;
    private readonly TimeSpan _timeout;

    public OsmSiteFetcher() : this(CreateHttpHandler()) { }

    // The injected handler is a trusted transport seam for deterministic tests, not user-configurable input.
    public OsmSiteFetcher(HttpMessageHandler handler, TimeSpan? timeout = null)
    {
        if (handler is HttpClientHandler native)
        {
            native.AllowAutoRedirect = false;
            native.UseProxy = true;
            native.UseCookies = false;
            native.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
        }
        _timeout = timeout ?? TimeSpan.FromSeconds(45);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(2)) throw SiteI18n.Error("site.invalidData");
        _client = new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static HttpClientHandler CreateHttpHandler() => new()
    { AllowAutoRedirect = false, UseProxy = true, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate, UseCookies = false };

    public async Task<SiteContextModel> FetchAsync(SiteOrigin origin, string? endpointUrl = null, CancellationToken cancellationToken = default)
    {
        var endpoints = endpointUrl is null ? OverpassQueryBuilder.DefaultEndpoints.Select(OverpassQueryBuilder.ValidateEndpoint).ToArray()
            : [OverpassQueryBuilder.ValidateEndpoint(endpointUrl)];
        var query = OverpassQueryBuilder.Build(origin);
        for (var index = 0; index < endpoints.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var hasFallback = index + 1 < endpoints.Length;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(_timeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, endpoints[index])
                { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["data"] = query }) };
                request.Headers.Accept.ParseAdd("application/json");
                request.Headers.UserAgent.ParseAdd("MikiRhino/1.0 (+https://github.com/mikidaren/MikiRhino)");
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                var status = (int)response.StatusCode;
                if (status is >= 300 and <= 399) throw Failure("site.redirectRejected", endpoints[index], "http", status);
                if (!response.IsSuccessStatusCode)
                {
                    if (hasFallback && (status is 403 or 429 || status is >= 500 and <= 599)) continue;
                    throw Failure("site.fetchFailed", endpoints[index], "http", status);
                }
                if (response.Content.Headers.ContentLength > OverpassQueryBuilder.MaxPayloadBytes)
                    throw Failure("site.tooLarge", endpoints[index], "payload", status);
                var json = await ReadPayloadAsync(response.Content, endpoints[index], status, deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                return OsmSiteParser.ParseOverpassJson(json, origin);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (hasFallback) continue;
                throw Failure("site.fetchTimedOut", endpoints[index], "timeout");
            }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (hasFallback) continue;
                throw Failure("site.fetchFailed", endpoints[index], "transport",
                    error is HttpRequestException { StatusCode: { } code } ? (int)code : null);
            }
            catch (InvalidOperationException error) when (error.Data["i18nKey"] is string key)
            {
                if (!error.Data.Contains("failureStage")) throw Failure(key, endpoints[index], "payload");
                throw;
            }
        }
        throw SiteI18n.Error("site.fetchFailed");
    }

    private static async Task<string> ReadPayloadAsync(HttpContent content, Uri endpoint, int status, CancellationToken token)
    {
        // Native HttpClientHandler negotiates and decodes gzip/deflate. A trusted
        // injected handler may return a remaining single encoded stream.
        var encodings = content.Headers.ContentEncoding.ToArray();
        if (encodings.Length > 1 || encodings.Any(encoding =>
            !encoding.Equals("gzip", StringComparison.OrdinalIgnoreCase) && !encoding.Equals("deflate", StringComparison.OrdinalIgnoreCase)))
            throw Failure("site.fetchFailed", endpoint, "encoding", status);
        await using var stream = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        if (encodings.Length == 0) return await OsmSiteParser.ReadBoundedAsync(stream, token).ConfigureAwait(false);
        await using Stream decoded = encodings[0].Equals("gzip", StringComparison.OrdinalIgnoreCase)
            ? new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true)
            : new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true);
        return await OsmSiteParser.ReadBoundedAsync(decoded, token).ConfigureAwait(false);
    }

    private static InvalidOperationException Failure(string key, Uri endpoint, string stage, int? status = null)
    {
        var error = SiteI18n.Error(key);
        // Expose only the shipped mirror hosts. A custom URL may contain sensitive naming.
        error.Data["endpointHost"] = OverpassQueryBuilder.DefaultEndpoints.Contains(endpoint.AbsoluteUri, StringComparer.Ordinal)
            ? endpoint.Host : "custom";
        error.Data["failureStage"] = stage;
        if (status.HasValue) error.Data["statusCode"] = status.Value;
        return error;
    }

    public void Dispose() => _client.Dispose();
}
