using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MikiRhino.Tools.Grasshopper.Engines;

/// <summary>Redacts credentials before metadata enters a panel, repair prompt or portable archive.</summary>
public static class GhSecretScrubber
{
    private const RegexOptions Flags = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking;
    private static readonly Regex Token = new(@"\b(?:Bearer|Basic)\s+[^\s,;\""']+|\b(?:sk-|sk_|gh[pousr]_|github_pat_|AKIA|AIza)[A-Za-z0-9_\-]{6,}", Flags);
    private static readonly Regex Assignment = new(@"(?<prefix>(?:api[ _-]?key|access[ _-]?token|refresh[ _-]?token|client[ _-]?secret|authorization|password|passwd|secret|token|密钥|密码)[\""']?\s*[:=：＝]\s*[\""']?)[^\s\""';,}\r\n]+", Flags);
    private static readonly Regex PrivateKey = new(@"-----BEGIN [^-]*(?:PRIVATE KEY|SECRET)[^-]*-----[\s\S]*?(?:-----END [^-]*-----|\z)", Flags);
    private static readonly Regex CredentialUrl = new(@"https?://[^\s<>\""']+", Flags);
    public static string Scrub(string text, IEnumerable<string>? secrets = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var secret in (secrets ?? []).Where(value => !string.IsNullOrEmpty(value)).Distinct(StringComparer.Ordinal).OrderByDescending(value => value.Length))
        {
            foreach (var encoded in new[] { secret, System.Net.WebUtility.HtmlEncode(secret), JsonSerializer.Serialize(secret)[1..^1],
                Uri.EscapeDataString(secret), Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)) }.Distinct(StringComparer.Ordinal))
                text = text.Replace(encoded, "[REDACTED]", StringComparison.Ordinal);
        }
        text = PrivateKey.Replace(text, "[REDACTED]");
        text = Token.Replace(text, "[REDACTED]");
        text = Assignment.Replace(text, match => match.Groups["prefix"].Value + "[REDACTED]");
        return CredentialUrl.Replace(text, match => Uri.TryCreate(match.Value, UriKind.Absolute, out var uri) &&
            (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0) ? "[REDACTED]" : match.Value);
    }
}
