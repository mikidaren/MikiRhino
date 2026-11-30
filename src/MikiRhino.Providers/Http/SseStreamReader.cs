using System.Runtime.CompilerServices;
using System.Text;
using MikiRhino.Core.Localization;

namespace MikiRhino.Providers.Http;

public readonly record struct SseEvent(string? Event, string Data);

public static class SseStreamReader
{
    private const int MaximumCharacters = 8 * 1024 * 1024;

    public static async IAsyncEnumerable<SseEvent> ReadAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true),
            detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        var data = new StringBuilder();
        string? eventName = null;
        await foreach (var line in ReadLinesAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (line.Length == 0)
            {
                if (data.Length > 0) yield return new(eventName, data.ToString(0, data.Length - 1));
                data.Clear();
                eventName = null;
                continue;
            }
            if (line[0] == ':') continue;
            var separator = line.IndexOf(':');
            var field = separator < 0 ? line : line[..separator];
            var value = separator < 0 ? "" : line[(separator + 1)..];
            if (value.StartsWith(' ')) value = value[1..];
            if (field == "event") eventName = value;
            if (field == "data") data.Append(value).Append('\n');
            if (data.Length > MaximumCharacters) throw I18nCatalog.Error("provider.invalidResponse");
        }
        if (data.Length > 0) yield return new(eventName, data.ToString(0, data.Length - 1));
    }

    private static async IAsyncEnumerable<string> ReadLinesAsync(
        StreamReader reader, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new char[4096];
        var line = new StringBuilder();
        var first = true;
        var afterCarriageReturn = false;
        int length;
        while ((length = await ReadChunkAsync(reader, buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var index = 0; index < length; index++)
            {
                var character = buffer[index];
                if (first)
                {
                    first = false;
                    if (character == '\uFEFF') continue;
                }
                if (character == '\n' && afterCarriageReturn)
                {
                    afterCarriageReturn = false;
                    continue;
                }
                afterCarriageReturn = character == '\r';
                if (character is '\r' or '\n')
                {
                    yield return line.ToString();
                    line.Clear();
                }
                else
                {
                    if (line.Length == MaximumCharacters) throw I18nCatalog.Error("provider.invalidResponse");
                    line.Append(character);
                }
            }
        }
        if (line.Length > 0) yield return line.ToString();
    }

    private static async ValueTask<int> ReadChunkAsync(
        StreamReader reader, Memory<char> buffer, CancellationToken cancellationToken)
    {
        try { return await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false); }
        catch (DecoderFallbackException) { throw I18nCatalog.Error("provider.invalidResponse"); }
        catch (Exception error) when (error is IOException or HttpRequestException ||
            error is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        { throw I18nCatalog.Error("provider.incompleteStream"); }
    }
}
