using System.Text.Json;
using MikiRhino.Tools.Ifc.Models;

namespace MikiRhino.Tools.Ifc.Engines;

public static class IfcReadbackParser
{
    private static readonly HashSet<string> SafeErrors = new(StringComparer.Ordinal)
        { "ifc.workerFailed", "ifc.geometryFailed", "ifc.semanticFailed", "ifc.readbackInvalid" };

    public static IfcReadbackResult Parse(string json)
    {
        try
        {
            if (json.Length > 512 * 1024) return Invalid();
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            var root = document.RootElement;
            var success = root.GetProperty("success").GetBoolean();
            var geometry = root.GetProperty("geometryVerified").GetBoolean();
            var counts = root.GetProperty("entityCounts").EnumerateObject().ToDictionary(item => item.Name, item => item.Value.GetInt32(), StringComparer.Ordinal);
            if (counts.Count > 128 || counts.Any(item => !item.Key.StartsWith("Ifc", StringComparison.Ordinal) || item.Key.Length > 80 ||
                    !item.Key.All(char.IsAsciiLetterOrDigit) || item.Value < 0 || item.Value > 1000000)) return Invalid();
            var errors = root.GetProperty("errors").EnumerateArray().Take(33)
                .Select(item => item.ValueKind == JsonValueKind.String && SafeErrors.Contains(item.GetString()!) ? item.GetString()! : "ifc.workerFailed").Distinct().ToArray();
            var projectHash = root.TryGetProperty("projectSha256", out var hash) && hash.ValueKind == JsonValueKind.String ? hash.GetString() : null;
            var ifcHash = root.TryGetProperty("ifcSha256", out var digest) && digest.ValueKind == JsonValueKind.String ? digest.GetString() : null;
            if (success && (ifcHash is null || ifcHash.Length != 64 || !ifcHash.All(Uri.IsHexDigit))) return Invalid();
            if (success && (!geometry || errors.Length > 0 || root.GetProperty("schema").GetString() != "IFC4" ||
                    !counts.TryGetValue("IfcProject", out var projects) || projects != 1 || projectHash is null || projectHash.Length != 64 || !projectHash.All(Uri.IsHexDigit))) return Invalid();
            return new(success, counts, success && geometry, errors.Length == 0 && !success ? ["ifc.workerFailed"] : errors, success ? projectHash : null, success ? ifcHash : null);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { return Invalid(); }
    }

    private static IfcReadbackResult Invalid() => new(false, new Dictionary<string, int>(), false, ["ifc.readbackInvalid"]);
}
