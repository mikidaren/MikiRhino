using System.Text.Json;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Tools.Grasshopper.Engines;

public static class GhTidyRevision
{
    // A write's immutable arguments carry the revision from the read-only plan through model/MCP approval.
    public static void Require(JsonElement arguments, string current, string locale = "en")
    {
        if (!arguments.TryGetProperty("expectedRevision", out var expected) || expected.ValueKind != JsonValueKind.String ||
            expected.GetString() is not { Length: 64 } value || !value.All(char.IsAsciiHexDigit))
            throw GhI18n.Error("gh.tidy.revisionRequired", locale);
        if (!string.Equals(value, current, StringComparison.Ordinal)) throw GhI18n.Error("gh.documentChanged", locale);
    }
}
