using System.Net;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using MikiRhino.Tools.Site.Engines;
using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Tests;

public sealed class OsmSiteFetcherTests
{
    private static readonly SiteOrigin Origin = new(48.137, 11.575, 2500);

    [Fact]
    public void ProductionTransportUsesSystemProxyAndBoundedCompressionWithoutRedirectsOrCookies()
    {
        using var handler = OsmSiteFetcher.CreateHttpHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.True(handler.UseProxy);
        Assert.False(handler.UseCookies);
        Assert.Equal(DecompressionMethods.GZip | DecompressionMethods.Deflate, handler.AutomaticDecompression);
    }

    [Theory]
    [InlineData("http://example.com/api/interpreter")] [InlineData("http://localhost:1234/interpreter")]
    [InlineData("ftp://example.com/interpreter")] [InlineData("/api/interpreter")]
    [InlineData("https://user:SECRET@example.com/interpreter")]
    [InlineData("https://example.com/interpreter?key=SECRET")] [InlineData("https://example.com/interpreter#SECRET")]
    public async Task RejectsNonHttpsAndCredentialBearingEndpointsBeforeAnyRequest(string endpoint)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var fetcher = new OsmSiteFetcher(handler);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.FetchAsync(Origin, endpoint));
        Assert.Equal("site.invalidEndpoint", error.Data["i18nKey"]);
        Assert.Equal(0, handler.Requests);
        Assert.DoesNotContain("SECRET", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostsBoundedQueryAndParsesOnlyAfterSuccessfulResponse()
    {
        var handler = new FakeHandler(async (request, cancellationToken) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Contains("MikiRhino/1.0", request.Headers.UserAgent.ToString(), StringComparison.Ordinal);
            Assert.Equal("https://example.com/interpreter", request.RequestUri!.AbsoluteUri);
            Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType!.MediaType);
            var payload = Uri.UnescapeDataString(await request.Content.ReadAsStringAsync(cancellationToken));
            Assert.Contains("[timeout:25]", payload, StringComparison.Ordinal);
            Assert.Contains($"[maxsize:{OverpassQueryBuilder.MaxPayloadBytes}]", payload, StringComparison.Ordinal);
            Assert.Contains("out+body+geom", payload, StringComparison.Ordinal);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(OsmSiteParserTests.Fixture("sample-overpass.json")) };
        });
        using var fetcher = new OsmSiteFetcher(handler);
        Assert.Equal(3, (await fetcher.FetchAsync(Origin, "https://example.com/interpreter")).Buildings.Count);
        Assert.Equal(1, handler.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.MovedPermanently, "site.redirectRejected")]
    [InlineData(HttpStatusCode.TemporaryRedirect, "site.redirectRejected")]
    [InlineData(HttpStatusCode.BadRequest, "site.fetchFailed")]
    [InlineData(HttpStatusCode.InternalServerError, "site.fetchFailed")]
    public async Task RejectsRedirectsAndErrorsWithoutReadingOrEchoingResponseBodies(HttpStatusCode status, string key)
    {
        var content = new ForbiddenContent();
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = content, Headers = { Location = new("https://SECRET.example/path") } }));
        using var fetcher = new OsmSiteFetcher(handler);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.FetchAsync(Origin, "https://example.com/interpreter"));
        Assert.Equal(key, error.Data["i18nKey"]);
        Assert.Equal((int)status, error.Data["statusCode"]);
        Assert.Equal("custom", error.Data["endpointHost"]);
        Assert.Equal("http", error.Data["failureStage"]);
        Assert.DoesNotContain("SECRET", error.ToString(), StringComparison.Ordinal);
        Assert.False(content.Read);
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task DefaultsRetryRateLimitAndServerErrorInOrderButCustomEndpointDoesNot()
    {
        var seen = new List<string>();
        var handler = new FakeHandler((request, _) =>
        {
            seen.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(seen.Count switch
            {
                1 => new HttpResponseMessage(HttpStatusCode.TooManyRequests),
                2 => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(OsmSiteParserTests.Fixture("sample-overpass.json")) }
            });
        });
        using var fetcher = new OsmSiteFetcher(handler);
        Assert.Equal(3, (await fetcher.FetchAsync(Origin)).Buildings.Count);
        Assert.Equal(OverpassQueryBuilder.DefaultEndpoints, seen);
        var custom = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        using var explicitFetcher = new OsmSiteFetcher(custom);
        Assert.Equal("site.fetchFailed", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            explicitFetcher.FetchAsync(Origin, OverpassQueryBuilder.DefaultEndpoint))).Data["i18nKey"]);
        Assert.Equal(1, custom.Requests);
    }

    [Fact]
    public async Task DefaultTimeoutCanUseNextMirrorButCallerCancellationNeverRetries()
    {
        var seen = new List<string>();
        var handler = new FakeHandler(async (request, token) =>
        {
            seen.Add(request.RequestUri!.AbsoluteUri);
            if (seen.Count == 1) await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(OsmSiteParserTests.Fixture("sample-overpass.json")) };
        });
        using var fetcher = new OsmSiteFetcher(handler, TimeSpan.FromMilliseconds(100));
        Assert.Equal(3, (await fetcher.FetchAsync(Origin)).Buildings.Count);
        Assert.Equal(OverpassQueryBuilder.DefaultEndpoints.Take(2), seen);
        using var caller = new CancellationTokenSource();
        var cancelHandler = new FakeHandler((_, token) =>
        {
            caller.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(token);
        });
        using var cancelled = new OsmSiteFetcher(cancelHandler);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.FetchAsync(Origin, cancellationToken: caller.Token));
        Assert.Equal(1, cancelHandler.Requests);
    }

    [Fact]
    public async Task RejectsOversizeContentLengthBeforeOpeningBody()
    {
        var content = new ForbiddenContent();
        content.Headers.ContentLength = OverpassQueryBuilder.MaxPayloadBytes + 1L;
        using var fetcher = new OsmSiteFetcher(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.FetchAsync(Origin));
        Assert.Equal("site.tooLarge", error.Data["i18nKey"]);
        Assert.False(content.Read);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ActualStreamingCapRejectsMissingOrDishonestContentLength(bool dishonestHeader)
    {
        var stream = new SizedStream(OverpassQueryBuilder.MaxPayloadBytes + 100000L);
        var content = new StreamContent(stream);
        if (dishonestHeader) content.Headers.ContentLength = 1;
        using var fetcher = new OsmSiteFetcher(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.FetchAsync(Origin));
        Assert.Equal("site.tooLarge", error.Data["i18nKey"]);
        Assert.InRange(stream.TotalRead, OverpassQueryBuilder.MaxPayloadBytes + 1L, OverpassQueryBuilder.MaxPayloadBytes + 81920L);
    }

    [Fact]
    public async Task EntireStreamIncludingSlowBodyIsBoundedByTimeout()
    {
        using var fetcher = new OsmSiteFetcher(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new BlockingStream()) })), TimeSpan.FromMilliseconds(20));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.FetchAsync(Origin));
        Assert.Equal("site.fetchTimedOut", error.Data["i18nKey"]);
    }

    [Fact]
    public async Task UserCancellationRemainsCancellationAndTransportErrorsDiscardInnerDetails()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var canceled = new OsmSiteFetcher(new FakeHandler((_, token) => Task.FromCanceled<HttpResponseMessage>(token)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled.FetchAsync(Origin, cancellationToken: cancellation.Token));
        using var failed = new OsmSiteFetcher(new FakeHandler((_, _) => throw new HttpRequestException("SECRET credentials, endpoint and body", new IOException("SECRET"))));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => failed.FetchAsync(Origin));
        Assert.Equal("site.fetchFailed", error.Data["i18nKey"]);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain("SECRET", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnsupportedCompressionIsRejectedWithoutOpeningBody()
    {
        var content = new ForbiddenContent();
        content.Headers.ContentEncoding.Add("unknown");
        using var fetcher = new OsmSiteFetcher(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => fetcher.FetchAsync(Origin));
        Assert.Equal("site.fetchFailed", error.Data["i18nKey"]);
        Assert.Equal("encoding", error.Data["failureStage"]);
        Assert.False(content.Read);
    }

    [Fact]
    public async Task GzipPayloadIsParsedAndExpansionRemainsBounded()
    {
        static HttpContent Compressed(byte[] bytes)
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(bytes);
            var content = new ByteArrayContent(output.ToArray());
            content.Headers.ContentEncoding.Add("gzip");
            return content;
        }

        var valid = Compressed(Encoding.UTF8.GetBytes(OsmSiteParserTests.Fixture("sample-overpass.json")));
        using var fetcher = new OsmSiteFetcher(new FakeHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = valid })));
        Assert.Equal(3, (await fetcher.FetchAsync(Origin)).Buildings.Count);
        var oversized = Compressed(new byte[OverpassQueryBuilder.MaxPayloadBytes + 1]);
        using var bomb = new OsmSiteFetcher(new FakeHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = oversized })));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => bomb.FetchAsync(Origin));
        Assert.Equal("site.tooLarge", error.Data["i18nKey"]);
        Assert.Equal("payload", error.Data["failureStage"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransportFailureOrForbiddenResponseRetriesNextDefaultMirror(bool transportFailure)
    {
        var seen = new List<string>();
        var handler = new FakeHandler((request, _) =>
        {
            seen.Add(request.RequestUri!.AbsoluteUri);
            if (seen.Count == 1)
            {
                if (transportFailure) throw new HttpRequestException("SECRET proxy credential");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(OsmSiteParserTests.Fixture("sample-overpass.json")) });
        });
        using var fetcher = new OsmSiteFetcher(handler);
        Assert.Equal(3, (await fetcher.FetchAsync(Origin)).Buildings.Count);
        Assert.Equal(OverpassQueryBuilder.DefaultEndpoints.Take(2), seen);
    }

    [Theory]
    [InlineData(48.137, 11.575, 1)] [InlineData(0, 179.999, 2)] [InlineData(0, -179.999, 2)]
    [InlineData(90, 45, 1)] [InlineData(-89.9999, -70, 1)]
    public void QueryBoxesAreBoundedAndWrapDatelineOrPoles(double latitude, double longitude, int boxes)
    {
        var query = OverpassQueryBuilder.Build(new(latitude, longitude, 2500));
        var matches = Regex.Matches(query, @"way\[highway\]\(([-\d.]+),([-\d.]+),([-\d.]+),([-\d.]+)\)");
        Assert.Equal(boxes, matches.Count);
        foreach (Match match in matches)
        {
            var values = match.Groups.Cast<Group>().Skip(1).Select(group => double.Parse(group.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Assert.InRange(values[0], -90, 90);
            Assert.InRange(values[2], -90, 90);
            Assert.InRange(values[1], -180, 180);
            Assert.InRange(values[3], -180, 180);
            Assert.True(values[0] < values[2]);
            Assert.True(values[1] < values[3]);
            Assert.InRange(values[2] - values[0], 0, .046);
        }
        Assert.DoesNotContain("SECRET", SiteI18n.Text("site.fetchFailed", "zh-CN"), StringComparison.Ordinal);
    }

    [Fact]
    public void ToolDescriptorsAndLocalizationsPreserveApprovalAndReadOnlyClassification()
    {
        var english = SiteToolDefinitions.ForLocale();
        var chinese = SiteToolDefinitions.ForLocale("zh-CN");
        Assert.False(english[0].ReadOnly);
        Assert.True(english[0].Destructive);
        Assert.True(english[1].ReadOnly);
        Assert.False(english[1].Destructive);
        Assert.Equal("site_fetch_osm", english[0].Name);
        Assert.Equal("site_analyze_context", english[1].Name);
        for (var i = 0; i < english.Count; i++)
        {
            Assert.NotEqual(english[i].Description, chinese[i].Description);
            Assert.Equal(english[i].Parameters.GetRawText(), chinese[i].Parameters.GetRawText());
        }
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { Requests++; return send(request, cancellationToken); }
    }

    private sealed class ForbiddenContent : HttpContent
    {
        public bool Read { get; private set; }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) { Read = true; throw new InvalidOperationException("SECRET body must never be read"); }
    }

    private class SizedStream(long size) : Stream
    {
        public long TotalRead { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => TotalRead; set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = (int)Math.Min(count, size - TotalRead);
            Array.Fill(buffer, (byte)' ', offset, read);
            TotalRead += read;
            return read;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = (int)Math.Min(buffer.Length, size - TotalRead);
            buffer.Span[..read].Fill((byte)' ');
            TotalRead += read;
            return ValueTask.FromResult(read);
        }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class BlockingStream() : SizedStream(0)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        { await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); return 0; }
    }
}
