using System.Text.Json;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Engines;

public static class LinkedContextBudgeter
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static LinkedContext Collect(IEnumerable<LinkedFileEntry> links, Func<LinkedFileEntry, LinkedModelSummary> inspect,
        int maxEntries = 8, int maxBytes = 8192)
    {
        if (maxEntries is < 1 or > 64 || maxBytes is < 64 or > 65536)
            throw new ArgumentOutOfRangeException(nameof(maxEntries));
        var entries = new List<LinkedModelSummary>();
        var result = new LinkedContext(entries, false);
        foreach (var link in links.Where(l => l.Kind == LinkKind.Model3dm).OrderBy(l => l.RelativePath, StringComparer.Ordinal).ThenBy(l => l.Id, StringComparer.Ordinal))
        {
            if (entries.Count == maxEntries) return result with { Truncated = true };
            var summary = inspect(link);
            entries.Add(summary);
            if (JsonSerializer.SerializeToUtf8Bytes(result, Json).Length > maxBytes)
            {
                result = result with { Truncated = true };
                entries[^1] = summary with { ObjectCountsByType = new Dictionary<string, int>(), BoundingBoxMinMax = null, Truncated = true };
                if (JsonSerializer.SerializeToUtf8Bytes(result, Json).Length > maxBytes) entries.RemoveAt(entries.Count - 1);
                return result;
            }
        }
        return result;
    }
}
