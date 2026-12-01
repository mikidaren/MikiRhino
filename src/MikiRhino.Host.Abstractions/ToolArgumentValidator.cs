using System.Globalization;
using System.Text.Json;

namespace MikiRhino.Host.Abstractions;

/// <summary>Validates the bounded JSON-schema subset used by native CAD tools, including nested tool-pack arguments.</summary>
public static class ToolArgumentValidator
{
    public static bool IsValid(JsonElement value, JsonElement rule) => Validate(value, rule, 0);

    private static bool Validate(JsonElement value, JsonElement rule, int depth)
    {
        if (depth > 16 || !rule.TryGetProperty("type", out var type)) return false;
        if (rule.TryGetProperty("enum", out var choices) && !choices.EnumerateArray().Any(choice => Key(choice) == Key(value))) return false;
        switch (type.GetString())
        {
            case "object":
                if (value.ValueKind != JsonValueKind.Object) return false;
                var properties = rule.GetProperty("properties");
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in value.EnumerateObject())
                    if (!names.Add(property.Name) || !properties.TryGetProperty(property.Name, out var child) || !Validate(property.Value, child, depth + 1)) return false;
                return !rule.TryGetProperty("required", out var required) || required.EnumerateArray().All(p => names.Contains(p.GetString()!));
            case "string":
                if (value.ValueKind != JsonValueKind.String) return false;
                var text = value.GetString()!;
                if (string.IsNullOrWhiteSpace(text) || !Bound(text.Length, rule, "minLength", "maxLength")) return false;
                return !rule.TryGetProperty("format", out var format) || format.GetString() == "uuid" && Guid.TryParse(text, out var id) && id != Guid.Empty;
            case "number":
            case "integer":
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || !double.IsFinite(number) ||
                    type.GetString() == "integer" && !value.TryGetInt32(out _)) return false;
                return Bound(number, rule, "minimum", "maximum") &&
                    (!rule.TryGetProperty("exclusiveMinimum", out var min) || number > min.GetDouble()) &&
                    (!rule.TryGetProperty("exclusiveMaximum", out var max) || number < max.GetDouble());
            case "boolean": return value.ValueKind is JsonValueKind.True or JsonValueKind.False;
            case "array":
                if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > 1000 || !Bound(value.GetArrayLength(), rule, "minItems", "maxItems")) return false;
                var items = rule.GetProperty("items");
                if (!value.EnumerateArray().All(item => Validate(item, items, depth + 1))) return false;
                return !rule.TryGetProperty("uniqueItems", out var unique) || !unique.GetBoolean() ||
                    value.EnumerateArray().Select(Key).Distinct(StringComparer.Ordinal).Count() == value.GetArrayLength();
            default: return false;
        }
    }

    private static bool Bound(double value, JsonElement rule, string minimum, string maximum) =>
        (!rule.TryGetProperty(minimum, out var min) || value >= min.GetDouble()) &&
        (!rule.TryGetProperty(maximum, out var max) || value <= max.GetDouble());

    private static string Key(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => "s:" + (Guid.TryParse(value.GetString(), out var id) ? id.ToString("D") : value.GetString()),
        JsonValueKind.Number when value.TryGetDouble(out var number) => "n:" + number.ToString("R", CultureInfo.InvariantCulture),
        _ => value.GetRawText()
    };
}
