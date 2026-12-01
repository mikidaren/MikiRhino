using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Sessions;

/// <summary>A display-only summary. Tool arguments, results, images, settings and approvals have no fields here.</summary>
public sealed record SessionSummaryEntry(string Role, string Text)
{
    public override string ToString() => nameof(SessionSummaryEntry) + " { Text = [REDACTED] }";
}

/// <summary>Bounded, atomic per-file history. Unsaved documents deliberately have no persistent identity.</summary>
public sealed class SessionHistoryStore(string directory)
{
    public const int MaximumEntries = 40;
    public const int MaximumTextCharacters = 1200;
    public const int MaximumFileBytes = 320 * 1024;
    private readonly string _directory = Path.GetFullPath(directory);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(100);

    public static string DocumentKey(string documentPath)
    {
        if (!Path.IsPathFullyQualified(documentPath)) throw I18nCatalog.Error("session.invalidPath");
        var path = Path.GetFullPath(documentPath).Normalize(NormalizationForm.FormC);
        if (OperatingSystem.IsWindows()) path = path.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path))).ToLowerInvariant();
    }

    public static IReadOnlyList<SessionSummaryEntry> Sanitize(IEnumerable<SessionSummaryEntry> entries, IEnumerable<string> secrets)
    {
        // Redact before truncation: a credential crossing the truncation boundary must not leave a prefix behind.
        var known = secrets.Where(secret => !string.IsNullOrEmpty(secret)).Distinct(StringComparer.Ordinal).OrderByDescending(secret => secret.Length).ToArray();
        return entries.Where(entry => entry.Role is "user" or "assistant").TakeLast(MaximumEntries)
            .Select(entry => new SessionSummaryEntry(entry.Role, SanitizeText(entry.Text, known))).Where(entry => entry.Text.Length > 0).ToArray();
    }

    internal static string SanitizeText(string? text, IReadOnlyList<string> known)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        // Large source content is omitted whole, never partially stored; bounds also cap regex work.
        if (text.Length > 128 * 1024) return "[REDACTED]";
        foreach (var secret in known)
        {
            text = text.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
            text = text.Replace(System.Net.WebUtility.HtmlEncode(secret), "[REDACTED]", StringComparison.Ordinal);
            text = text.Replace(JsonSerializer.Serialize(secret)[1..^1], "[REDACTED]", StringComparison.Ordinal);
            text = text.Replace(Uri.EscapeDataString(secret), "[REDACTED]", StringComparison.OrdinalIgnoreCase);
            text = text.Replace(Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)), "[REDACTED]", StringComparison.Ordinal);
        }
        try
        {
            string Remove(string pattern, RegexOptions options = RegexOptions.IgnoreCase) => Regex.Replace(text, pattern, "[REDACTED]", options | RegexOptions.CultureInvariant, MatchTimeout);
            text = Remove(@"-----BEGIN [^-]*(?:PRIVATE KEY|SECRET)[^-]*-----[\s\S]*?(?:-----END [^-]*-----|\z)");
            text = Remove(@"data:[^\s,]*,[A-Za-z0-9+/=_\-\s]*");
            text = Remove(@"(?:api[ _-]?key|access[ _-]?token|refresh[ _-]?token|client[ _-]?secret|authorization|password|passwd|secret|token|密钥|密码|口令)[""']?\s*[:=：＝]\s*[^\r\n]*");
            text = Remove(@"\b(?:Bearer|Basic)\s+[^\s,;]+|\b(?:sk-|sk_|gh[pousr]_|github_pat_|AKIA|AIza)[A-Za-z0-9_\-]{6,}");
            text = Remove(@"https?://[^\s<>""']+"); // URLs can carry credentials in userinfo, paths, queries and fragments.
            text = Remove(@"[A-Za-z0-9+/=_\-]{16,}(?:[ \t\r\n]+[A-Za-z0-9+/=_\-]{16,})+", RegexOptions.None);
            text = Remove(@"[A-Za-z0-9+/=_\-]{64,}", RegexOptions.None); // Includes raw image/base64 and opaque tokens.
            text = Regex.Replace(text, @"[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]", "", RegexOptions.None, MatchTimeout);
        }
        catch (RegexMatchTimeoutException) { return "[REDACTED]"; }
        text = text.Trim();
        if (text.Length <= MaximumTextCharacters) return text;
        var length = MaximumTextCharacters - 1;
        if (char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length] + "…";
    }

    public async Task<IReadOnlyList<SessionSummaryEntry>> LoadAsync(string documentPath, IEnumerable<string> secrets, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(_directory, DocumentKey(documentPath) + ".json");
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            if (stream.Length > MaximumFileBytes) return [];
            using var json = await JsonDocument.ParseAsync(stream, new JsonDocumentOptions { MaxDepth = 4 }, cancellationToken).ConfigureAwait(false);
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() > MaximumEntries) return [];
            var entries = new List<SessionSummaryEntry>();
            foreach (var row in json.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) return [];
                var fields = row.EnumerateObject().ToArray();
                if (fields.Length != 2 || fields.Count(field => field.Name == "role") != 1 || fields.Count(field => field.Name == "text") != 1 ||
                    fields.Any(field => field.Value.ValueKind != JsonValueKind.String)) return [];
                var role = row.GetProperty("role").GetString()!;
                if (role is not ("user" or "assistant")) return [];
                entries.Add(new(role, row.GetProperty("text").GetString()!));
            }
            return Sanitize(entries, secrets);
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException) { return []; }
        finally { _gate.Release(); }
    }

    public async Task SaveAsync(string documentPath, IEnumerable<SessionSummaryEntry> entries, IEnumerable<string> secrets, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(_directory, DocumentKey(documentPath) + ".json");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(Sanitize(entries, secrets), Options);
        if (bytes.Length > MaximumFileBytes) throw I18nCatalog.Error("session.writeFailed");
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(_directory);
            temporary = Path.Combine(_directory, $".{Guid.NewGuid():N}.tmp");
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw I18nCatalog.Error("session.writeFailed"); }
        finally
        {
            try { if (temporary is not null && File.Exists(temporary)) File.Delete(temporary); }
            finally { _gate.Release(); }
        }
    }
}
