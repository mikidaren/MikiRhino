using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

/// <summary>Maps primitive skill arguments to an already-open, explicitly associated definition.</summary>
public sealed class GhSkillParameterBinder
{
    private static readonly HashSet<string> RootKeywords = new(StringComparer.Ordinal)
    { "type", "properties", "required", "additionalProperties", "description", "title", "$comment" };
    private static readonly HashSet<string> PropertyKeywords = new(StringComparer.Ordinal)
    { "type", "description", "title", "$comment", "minimum", "maximum", "minLength", "maxLength", "enum", "x-gh-target" };
    public ToolDescriptor ToToolDescriptor(SkillDefinition skill, string name, string description, string locale = "en")
    {
        if (skill.ExecutionMode != SkillExecutionMode.Grasshopper) throw GhI18n.Error("gh.skill.invalid", locale);
        _ = ValidateSchema(skill.Parameters, locale);
        var schema = JsonNode.Parse(skill.Parameters.GetRawText())!.AsObject();
        schema["additionalProperties"] = false;
        if (schema["properties"] is JsonObject properties)
            foreach (var property in properties)
                if (property.Value is JsonObject rule) rule.Remove("x-gh-target");
        return new(name, description, JsonSerializer.SerializeToElement(schema), skill.ReadOnly, Destructive: !skill.ReadOnly);
    }

    public GhSkillBinding Bind(SkillDefinition skill, JsonElement arguments, GhGraphSnapshot graph, string locale = "en")
    {
        var properties = ValidateSchema(skill.Parameters, locale);
        var path = ValidateEntry(skill, locale);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.IsNullOrWhiteSpace(graph.RuntimeId) || graph.RuntimeId == "0" || string.IsNullOrWhiteSpace(graph.DefinitionPath) ||
            !string.Equals(path, Path.GetFullPath(graph.DefinitionPath), comparison))
            throw GhI18n.Error("gh.skill.definition", locale);
        if (arguments.ValueKind != JsonValueKind.Object || Encoding.UTF8.GetByteCount(arguments.GetRawText()) > 65536)
            throw GhI18n.Error("gh.skill.invalid", locale);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var requests = new List<GhParameterRequest>();
        foreach (var argument in arguments.EnumerateObject())
        {
            if (!names.Add(argument.Name) || !properties.TryGetProperty(argument.Name, out var rule) || !Matches(argument.Value, rule))
                throw GhI18n.Error("gh.skill.invalid", locale);
            requests.Add(new(rule.TryGetProperty("x-gh-target", out var target) ? target.GetString()! : argument.Name, argument.Value.Clone()));
        }
        if (skill.Parameters.TryGetProperty("required", out var required))
        {
            foreach (var field in required.EnumerateArray())
                if (!names.Contains(field.GetString()!))
                    throw GhI18n.Error("gh.skill.invalid", locale);
        }
        return new(path, new GhParameterPatchPlanner().Plan(graph, requests, locale: locale), skill.ReadOnly);
    }

    public string ValidateEntry(SkillDefinition skill, string locale = "en")
    {
        if (skill.ExecutionMode != SkillExecutionMode.Grasshopper) throw GhI18n.Error("gh.skill.invalid", locale);
        var validated = new SkillValidator().Validate(skill);
        var path = validated.Skill?.ResolvedEntryScriptPath;
        if (!validated.IsValid || path is null || !string.Equals(path, skill.ResolvedEntryScriptPath,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            Path.GetExtension(path).ToLowerInvariant() is not (".gh" or ".ghx"))
            throw GhI18n.Error("gh.skill.path", locale);
        try
        {
            for (FileSystemInfo? node = new FileInfo(path); node is not null; node = node is FileInfo file ? file.Directory : ((DirectoryInfo)node).Parent)
                if (!node.Exists || node.LinkTarget is not null || (node.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw GhI18n.Error("gh.skill.path", locale);
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        { throw GhI18n.Error("gh.skill.path", locale); }
    }

    private static JsonElement ValidateSchema(JsonElement schema, string locale)
    {
        if (schema.ValueKind != JsonValueKind.Object || Encoding.UTF8.GetByteCount(schema.GetRawText()) > 65536 ||
            !UniqueSupportedKeywords(schema, RootKeywords) || !schema.TryGetProperty("type", out var rootType) ||
            rootType.ValueKind != JsonValueKind.String || rootType.GetString() != "object" ||
            !schema.TryGetProperty("properties", out var properties) || properties.ValueKind != JsonValueKind.Object ||
            schema.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind != JsonValueKind.False)
            throw GhI18n.Error("gh.skill.invalid", locale);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in properties.EnumerateObject())
        {
            var rule = property.Value;
            if (string.IsNullOrWhiteSpace(property.Name) || property.Name.Length > 256 || !names.Add(property.Name) ||
                names.Count > GhParameterPatchPlanner.MaximumPatches || rule.ValueKind != JsonValueKind.Object ||
                !UniqueSupportedKeywords(rule, PropertyKeywords) || !rule.TryGetProperty("type", out var type) ||
                type.ValueKind != JsonValueKind.String || type.GetString() is not ("number" or "integer" or "string" or "boolean"))
                throw GhI18n.Error("gh.skill.invalid", locale);
            foreach (var keyword in rule.EnumerateObject())
            {
                var valid = keyword.Name switch
                {
                    "minimum" or "maximum" => type.GetString() is "number" or "integer" &&
                        keyword.Value.ValueKind == JsonValueKind.Number && keyword.Value.TryGetDecimal(out _),
                    "minLength" or "maxLength" => type.GetString() == "string" && keyword.Value.ValueKind == JsonValueKind.Number &&
                        keyword.Value.TryGetInt32(out var length) && length >= 0,
                    "x-gh-target" => keyword.Value.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(keyword.Value.GetString()) && keyword.Value.GetString()!.Length <= 256,
                    "enum" => keyword.Value.ValueKind == JsonValueKind.Array && keyword.Value.GetArrayLength() is > 0 and <= 256 &&
                        keyword.Value.EnumerateArray().All(choice => Matches(choice, rule, checkEnum: false)),
                    _ => true
                };
                if (!valid) throw GhI18n.Error("gh.skill.invalid", locale);
            }
            if (rule.TryGetProperty("minimum", out var min) && rule.TryGetProperty("maximum", out var max) && min.GetDecimal() > max.GetDecimal() ||
                rule.TryGetProperty("minLength", out var minLength) && rule.TryGetProperty("maxLength", out var maxLength) && minLength.GetInt32() > maxLength.GetInt32())
                throw GhI18n.Error("gh.skill.invalid", locale);
        }
        if (schema.TryGetProperty("required", out var required))
        {
            if (required.ValueKind != JsonValueKind.Array) throw GhI18n.Error("gh.skill.invalid", locale);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var name in required.EnumerateArray())
                if (name.ValueKind != JsonValueKind.String || !seen.Add(name.GetString()!) || !names.Contains(name.GetString()!))
                    throw GhI18n.Error("gh.skill.invalid", locale);
        }
        return properties;
    }

    private static bool UniqueSupportedKeywords(JsonElement schema, HashSet<string> allowed)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return schema.EnumerateObject().All(keyword => seen.Add(keyword.Name) && allowed.Contains(keyword.Name) &&
            (keyword.Name is not ("description" or "title" or "$comment") ||
            keyword.Value.ValueKind == JsonValueKind.String && keyword.Value.GetString()!.Length <= 8192));
    }

    private static bool Matches(JsonElement value, JsonElement rule, bool checkEnum = true)
    {
        var type = rule.GetProperty("type").GetString();
        var valid = type switch
        {
            "string" => value.ValueKind == JsonValueKind.String && (!rule.TryGetProperty("maxLength", out var maxLength) ||
                maxLength.ValueKind == JsonValueKind.Number && maxLength.TryGetInt32(out var length) && length >= 0 && value.GetString()!.EnumerateRunes().Count() <= length) &&
                (!rule.TryGetProperty("minLength", out var minLength) || minLength.ValueKind == JsonValueKind.Number &&
                minLength.TryGetInt32(out var minimumLength) && minimumLength >= 0 && value.GetString()!.EnumerateRunes().Count() >= minimumLength),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "number" or "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number) &&
                (type != "integer" || decimal.Truncate(number) == number) &&
                (!rule.TryGetProperty("minimum", out var min) || min.ValueKind == JsonValueKind.Number && min.TryGetDecimal(out var lower) && number >= lower) &&
                (!rule.TryGetProperty("maximum", out var max) || max.ValueKind == JsonValueKind.Number && max.TryGetDecimal(out var upper) && number <= upper),
            _ => false
        };
        if (!valid || !checkEnum || !rule.TryGetProperty("enum", out var choices)) return valid;
        return choices.ValueKind == JsonValueKind.Array && choices.EnumerateArray().Any(choice =>
            choice.ValueKind == value.ValueKind && (value.ValueKind == JsonValueKind.Number
                ? choice.TryGetDecimal(out var number) && number == value.GetDecimal() : choice.ToString() == value.ToString()));
    }
}
