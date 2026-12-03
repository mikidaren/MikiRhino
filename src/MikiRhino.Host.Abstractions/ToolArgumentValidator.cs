using System.Globalization;
using System.Text.Json;

namespace MikiRhino.Host.Abstractions;

/// <summary>Validates the bounded JSON-schema subset used by native CAD tools, including nested tool-pack arguments.</summary>
public static class ToolArgumentValidator
{
    public static bool IsValid(JsonElement value, JsonElement rule) => Validate(value, rule, 0);

    private static bool Validate(JsonElement value, JsonElement rule, int depth)
    {
        if (depth > 16 || rule.ValueKind != JsonValueKind.Object) return false;
        var hasAnyOf = rule.TryGetProperty("anyOf", out var anyOf);
        var hasOneOf = rule.TryGetProperty("oneOf", out var oneOf);
        if (hasAnyOf && (anyOf.ValueKind != JsonValueKind.Array ||
            !anyOf.EnumerateArray().Any(branch => Validate(value, branch, depth + 1)))) return false;
        if (hasOneOf && (oneOf.ValueKind != JsonValueKind.Array ||
            oneOf.EnumerateArray().Count(branch => Validate(value, branch, depth + 1)) != 1)) return false;
        var hasEnum = rule.TryGetProperty("enum", out var choices);
        if (hasEnum &&
            (choices.ValueKind != JsonValueKind.Array || !choices.EnumerateArray().Any(choice => Key(choice) == Key(value)))) return false;
        // Combinators and discriminators may stand alone or constrain a sibling type.
        // Required-only branches in gh_patch_graph select exactly one document source.
        if (!rule.TryGetProperty("type", out var type))
        {
            if (rule.TryGetProperty("required", out var requiredOnly))
                return requiredOnly.ValueKind == JsonValueKind.Array && value.ValueKind == JsonValueKind.Object &&
                    requiredOnly.EnumerateArray().All(p => p.ValueKind == JsonValueKind.String && value.TryGetProperty(p.GetString()!, out _));
            return hasAnyOf || hasOneOf || hasEnum;
        }
        if (type.ValueKind != JsonValueKind.String) return false;
        switch (type.GetString())
        {
            case "object":
                if (value.ValueKind != JsonValueKind.Object) return false;
                rule.TryGetProperty("properties", out var properties);
                rule.TryGetProperty("additionalProperties", out var additional);
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in value.EnumerateObject())
                {
                    if (!names.Add(property.Name) || names.Count > 1000) return false;
                    if (properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(property.Name, out var child))
                    { if (!Validate(property.Value, child, depth + 1)) return false; }
                    else if (additional.ValueKind != JsonValueKind.Object || string.IsNullOrWhiteSpace(property.Name) || property.Name.Length > 128 ||
                        property.Name.Any(char.IsControl) || property.Name is "__proto__" or "prototype" or "constructor" ||
                        !Validate(property.Value, additional, depth + 1)) return false;
                }
                return Bound(names.Count, rule, "minProperties", "maxProperties") &&
                    (!rule.TryGetProperty("required", out var required) || required.EnumerateArray().All(p => names.Contains(p.GetString()!)));
            case "string":
                if (value.ValueKind != JsonValueKind.String) return false;
                var text = value.GetString()!;
                if (string.IsNullOrWhiteSpace(text) && (!rule.TryGetProperty("minLength", out var minimumText) || minimumText.GetInt32() != 0) ||
                    !Bound(text.Length, rule, "minLength", "maxLength")) return false;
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
                // Unspecified arrays retain the original 1,000-item cap. Larger declared arrays are still bounded.
                var arrayCap = rule.TryGetProperty("maxItems", out var declared) && declared.TryGetInt32(out var limit)
                    ? Math.Min(limit, 2500) : 1000;
                if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() > arrayCap || !Bound(value.GetArrayLength(), rule, "minItems", "maxItems")) return false;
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
