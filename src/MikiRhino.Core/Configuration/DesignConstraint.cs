using System.Text.Json.Serialization;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Sessions;

namespace MikiRhino.Core.Configuration;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DesignConstraint(string Id, string Label, string RuleText, bool Enabled = true, string Status = "Unknown")
{
    public const int MaximumCount = 16;
    public static bool ValidId(string? id) => id is { Length: > 0 and <= 64 } &&
        id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    public static bool ValidText(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 256 &&
        !text.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);

    public static IReadOnlyList<DesignConstraint> Snapshot(IReadOnlyList<DesignConstraint>? rows, IReadOnlyList<string>? secrets = null)
    {
        if (rows is null) return [];
        if (rows.Count > MaximumCount) throw I18nCatalog.Error("constraints.invalid");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<DesignConstraint>(rows.Count);
        foreach (var row in rows)
        {
            if (row is null || !ValidId(row.Id) || !ids.Add(row.Id) || !ValidText(row.Label) || !ValidText(row.RuleText) ||
                row.Status is not ("Unknown" or "Pass" or "Fail") || SessionHistoryStore.SanitizeText(row.Id, secrets ?? []) != row.Id)
                throw I18nCatalog.Error("constraints.invalid");
            string Clean(string value)
            {
                var clean = SessionHistoryStore.SanitizeText(value, secrets ?? []);
                return clean.Length <= 256 ? clean : "[REDACTED]";
            }
            result.Add(row with { Label = Clean(row.Label), RuleText = Clean(row.RuleText) });
        }
        return result.AsReadOnly();
    }
    public override string ToString() => nameof(DesignConstraint) + " { Content = [REDACTED] }";
}
