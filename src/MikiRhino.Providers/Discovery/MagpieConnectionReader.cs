using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Security;

namespace MikiRhino.Providers.Discovery;

public enum MagpieConnectionReadStatus { Success, Missing, UnsafePath, TooLarge, Invalid, Unavailable }

public sealed class MagpieConnection
{
    public string BaseUrl { get; }
    public string Model { get; }
    [JsonIgnore] public string? ApiKey { get; }
    [JsonIgnore] public string? GatewayUrl { get; }

    internal MagpieConnection(string baseUrl, string model, string? apiKey, string? gatewayUrl) =>
        (BaseUrl, Model, ApiKey, GatewayUrl) = (baseUrl, model, apiKey, gatewayUrl);

    public override string ToString() => "MagpieConnection { ApiKey = [redacted] }";
}

public sealed record MagpieConnectionReadResult(MagpieConnectionReadStatus Status,
    [property: JsonIgnore] MagpieConnection? Connection, string? ErrorKey)
{
    public override string ToString() => $"MagpieConnectionReadResult {{ Status = {Status} }}";
}

public sealed class MagpieConnectionReader(string? path = null)
{
    public const int MaximumFileBytes = 64 * 1024;

    public async Task<MagpieConnectionReadResult> ReadAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        byte[]? bytes = null;
        try
        {
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (path is null && string.IsNullOrWhiteSpace(profile)) return Failed(MagpieConnectionReadStatus.Unavailable);
            var full = Path.GetFullPath(path ?? Path.Combine(profile, ".config", "miki-rhino", "magpie-connection.json"));
            if (!SafePath(full)) return Failed(MagpieConnectionReadStatus.UnsafePath);
            var info = new FileInfo(full);
            if ((info.Attributes & (FileAttributes.Directory | FileAttributes.Device)) != 0) return Failed(MagpieConnectionReadStatus.Invalid);
            if (info.Length <= 0) return Failed(MagpieConnectionReadStatus.Invalid);
            if (info.Length > MaximumFileBytes) return Failed(MagpieConnectionReadStatus.TooLarge);
            await using var stream = new FileStream(full, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (!SafePath(full)) return Failed(MagpieConnectionReadStatus.UnsafePath);
            if (stream.Length > MaximumFileBytes) return Failed(MagpieConnectionReadStatus.TooLarge);
            bytes = new byte[MaximumFileBytes + 1];
            var length = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            if (length > MaximumFileBytes) return Failed(MagpieConnectionReadStatus.TooLarge);
            if (!SafePath(full)) return Failed(MagpieConnectionReadStatus.UnsafePath);
            ct.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(bytes.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 8 });
            return Parse(document.RootElement);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        { return Failed(MagpieConnectionReadStatus.Missing); }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        { return Failed(MagpieConnectionReadStatus.Invalid); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        { return Failed(MagpieConnectionReadStatus.Unavailable); }
        finally { if (bytes is not null) CryptographicOperations.ZeroMemory(bytes); }
    }

    private static MagpieConnectionReadResult Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().GroupBy(property => property.Name).Any(group => group.Count() > 1) ||
            !Text(root, "baseUrl", true, out var baseUrl) || !Text(root, "model", true, out var model) ||
            !Text(root, "apiKey", false, out var apiKey) || !Text(root, "gatewayUrl", false, out var gatewayUrl))
            return Failed(MagpieConnectionReadStatus.Invalid);
        var endpoint = LocalBridgeEndpoint.Validate(baseUrl!);
        if (endpoint.Scheme != Uri.UriSchemeHttp) return Failed(MagpieConnectionReadStatus.Invalid);
        var normalized = endpoint.AbsoluteUri.TrimEnd('/');
        if (!string.IsNullOrEmpty(apiKey) && (normalized.Contains(apiKey, StringComparison.Ordinal) || model!.Contains(apiKey, StringComparison.Ordinal)))
            return Failed(MagpieConnectionReadStatus.Invalid);
        return new(MagpieConnectionReadStatus.Success, new(normalized, model!, apiKey, gatewayUrl), null);
    }

    private static bool Text(JsonElement root, string name, bool required, out string? text)
    {
        text = null;
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return !required;
        if (value.ValueKind != JsonValueKind.String) return false;
        text = value.GetString()!;
        return text.Length <= 4096 && !text.Any(char.IsControl) && (!required || !string.IsNullOrWhiteSpace(text));
    }

    // Check ancestors before descendants, including dangling links, before opening or parsing any contents.
    private static bool SafePath(string full)
    {
        var parts = new Stack<string>();
        for (var part = full; !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part)) parts.Push(part);
        foreach (var part in parts)
        {
            if (new FileInfo(part).LinkTarget is not null || (File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0) return false;
        }
        return true;
    }

    private static MagpieConnectionReadResult Failed(MagpieConnectionReadStatus status) => new(status, null, status switch
    {
        MagpieConnectionReadStatus.Missing => "magpie.connectionMissing",
        MagpieConnectionReadStatus.UnsafePath => "magpie.connectionUnsafePath",
        MagpieConnectionReadStatus.TooLarge => "magpie.connectionTooLarge",
        MagpieConnectionReadStatus.Invalid => "magpie.connectionInvalid",
        _ => "magpie.connectionReadFailed"
    });
}
