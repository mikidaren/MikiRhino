using System.Net;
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
            native.UseProxy = false;
            native.AutomaticDecompression = DecompressionMethods.None;
        }
        _timeout = timeout ?? TimeSpan.FromSeconds(45);
        if (_timeout <= TimeSpan.Zero || _timeout > TimeSpan.FromMinutes(2)) throw SiteI18n.Error("site.invalidData");
        _client = new HttpClient(handler, true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static HttpClientHandler CreateHttpHandler() => new()
    { AllowAutoRedirect = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.None, UseCookies = false };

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
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                var status = (int)response.StatusCode;
                if (status is >= 300 and <= 399) throw SiteI18n.Error("site.redirectRejected");
                if (!response.IsSuccessStatusCode)
                {
                    if (hasFallback && (status == 429 || status is >= 500 and <= 599)) continue;
                    throw SiteI18n.Error("site.fetchFailed");
                }
                if (response.Content.Headers.ContentLength > OverpassQueryBuilder.MaxPayloadBytes) throw SiteI18n.Error("site.tooLarge");
                if (response.Content.Headers.ContentEncoding.Count != 0) throw SiteI18n.Error("site.fetchFailed");
                await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                var json = await OsmSiteParser.ReadBoundedAsync(stream, deadline.Token).ConfigureAwait(false);
                deadline.Token.ThrowIfCancellationRequested();
                return OsmSiteParser.ParseOverpassJson(json, origin);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (hasFallback) continue;
                throw SiteI18n.Error("site.fetchTimedOut");
            }
            catch (Exception error) when (error is HttpRequestException or IOException)
            { throw SiteI18n.Error("site.fetchFailed"); }
        }
        throw SiteI18n.Error("site.fetchFailed");
    }

    public void Dispose() => _client.Dispose();
}
