using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MikiRhino.McpServer;

// One HTTP/1.1 exchange per connection. Explicit framing and bounded reads prevent
// request smuggling and keep incomplete or oversized clients from retaining resources.
internal sealed class LoopbackHttpConnection(Stream stream, int bodyLimit)
{
    private const int HeaderLimit = 16 * 1024;
    private int _headerBytes;
    private readonly byte[] _readBuffer = new byte[8192];
    private int _readOffset;
    private int _readCount;
    internal string Method { get; private set; } = "";
    internal string Target { get; private set; } = "";
    private readonly Dictionary<string, string> _headers = new(StringComparer.OrdinalIgnoreCase);
    internal string? Header(string name) => _headers.GetValueOrDefault(name);

    internal async Task ReadHeadersAsync(CancellationToken cancellationToken)
    {
        var request = (await ReadLineAsync(cancellationToken).ConfigureAwait(false)).Split(' ');
        if (request.Length != 3 || request[2] != "HTTP/1.1" || request[0].Length == 0 || !request[0].All(char.IsAsciiLetter)) throw new HttpFailure(400);
        Method = request[0]; Target = request[1];
        while (true)
        {
            var line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line.Length == 0) break;
            var separator = line.IndexOf(':');
            if (separator <= 0 || !line[..separator].All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) throw new HttpFailure(400);
            var key = line[..separator]; var value = line[(separator + 1)..].Trim(' ', '\t');
            if (!_headers.TryAdd(key, value))
            {
                if (key.Equals("Accept", StringComparison.OrdinalIgnoreCase)) _headers[key] += "," + value;
                else throw new HttpFailure(400);
            }
            if (_headers.Count > 64) throw new HttpFailure(431);
        }
        if (Header("Expect") is not null) throw new HttpFailure(417);
        if (Header("Content-Encoding") is { } encoding && !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase)) throw new HttpFailure(415);
    }

    internal bool Accepts(string mediaType) => Header("Accept")?.Split(',').Any(value =>
        MediaTypeWithQualityHeaderValue.TryParse(value, out var parsed) && parsed.Quality is not 0 &&
        string.Equals(parsed.MediaType, mediaType, StringComparison.OrdinalIgnoreCase)) == true;

    internal async Task<byte[]> ReadJsonBodyAsync(CancellationToken cancellationToken)
    {
        if (!MediaTypeHeaderValue.TryParse(Header("Content-Type"), out var type) ||
            !string.Equals(type.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            type.CharSet is { } charset && !charset.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase)) throw new HttpFailure(415);
        var transfer = Header("Transfer-Encoding"); var length = Header("Content-Length");
        if (transfer is not null && length is not null) throw new HttpFailure(400);
        if (transfer is null)
        {
            if (length is null) throw new HttpFailure(411);
            if (!long.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out var size)) throw new HttpFailure(400);
            if (size > bodyLimit) throw new HttpFailure(413);
            var body = new byte[(int)size];
            await ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
            return body;
        }
        if (!transfer.Equals("chunked", StringComparison.OrdinalIgnoreCase)) throw new HttpFailure(501);
        using var output = new MemoryStream();
        while (true)
        {
            // Chunk metadata shares the header budget; even empty/tiny chunks remain bounded.
            var line = await ReadLineAsync(cancellationToken).ConfigureAwait(false);
            var sizeText = line.Split(';', 2)[0];
            if (sizeText.Length == 0 || !int.TryParse(sizeText, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var size) || size < 0) throw new HttpFailure(400);
            if (output.Length + size > bodyLimit) throw new HttpFailure(413);
            if (size == 0)
            {
                if ((await ReadLineAsync(cancellationToken).ConfigureAwait(false)).Length != 0) throw new HttpFailure(400);
                return output.ToArray();
            }
            var chunk = new byte[size];
            await ReadExactlyAsync(chunk, cancellationToken).ConfigureAwait(false);
            output.Write(chunk);
            if ((await ReadLineAsync(cancellationToken).ConfigureAwait(false)).Length != 0) throw new HttpFailure(400);
        }
    }

    private async Task<string> ReadLineAsync(CancellationToken cancellationToken)
    {
        var line = new StringBuilder();
        while (true)
        {
            var c = (char)await ReadByteAsync(cancellationToken).ConfigureAwait(false);
            if (++_headerBytes > HeaderLimit) throw new HttpFailure(431);
            if (c == '\r')
            {
                var next = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
                if (++_headerBytes > HeaderLimit) throw new HttpFailure(431);
                if (next != '\n') throw new HttpFailure(400);
                return line.ToString();
            }
            if (c is < ' ' and not '\t' or > '~') throw new HttpFailure(400);
            line.Append(c);
        }
    }

    private async ValueTask<byte> ReadByteAsync(CancellationToken cancellationToken)
    {
        if (_readOffset == _readCount)
        {
            _readCount = await stream.ReadAsync(_readBuffer, cancellationToken).ConfigureAwait(false);
            _readOffset = 0;
            if (_readCount == 0) throw new EndOfStreamException();
        }
        return _readBuffer[_readOffset++];
    }

    private async Task ReadExactlyAsync(Memory<byte> destination, CancellationToken cancellationToken)
    {
        var buffered = Math.Min(destination.Length, _readCount - _readOffset);
        _readBuffer.AsMemory(_readOffset, buffered).CopyTo(destination);
        _readOffset += buffered;
        await stream.ReadExactlyAsync(destination[buffered..], cancellationToken).ConfigureAwait(false);
    }

    internal async Task ReplyAsync(int status, object? payload = null, string? sessionId = null)
    {
        var body = payload is null ? [] : JsonSerializer.SerializeToUtf8Bytes(payload);
        var headers = $"HTTP/1.1 {status} Response\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nMCP-Protocol-Version: {McpServerHost.ProtocolVersion}\r\nContent-Length: {body.Length}\r\n";
        if (body.Length != 0) headers += "Content-Type: application/json\r\n";
        if (sessionId is not null) headers += $"Mcp-Session-Id: {sessionId}\r\n";
        if (status == 401) headers += "WWW-Authenticate: Bearer realm=\"MikiRhino\"\r\n";
        if (status == 405) headers += "Allow: POST, DELETE\r\n";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await stream.WriteAsync(Encoding.ASCII.GetBytes(headers + "\r\n"), timeout.Token).ConfigureAwait(false);
        await stream.WriteAsync(body, timeout.Token).ConfigureAwait(false);
        await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
    }
}

internal sealed class HttpFailure(int status) : Exception
{
    internal int Status { get; } = status;
}
