using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Skills.Model;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace MikiRhino.Skills.Loading;

/// <summary>Reads bounded YAML metadata without constructing CLR types or expanding aliases.</summary>
public sealed class SkillFrontmatterParser
{
    public const int MaxDocumentCharacters = 1024 * 1024;
    public const int MaxFrontmatterCharacters = 64 * 1024;
    private const int MaximumDepth = 32;
    private const int MaximumNodes = 8192;
    private static readonly HashSet<string> Fields = new(StringComparer.Ordinal)
    {
        "id", "name", "nameZh", "version", "slashCommand", "description", "descriptionZh",
        "executionMode", "readOnly", "rhinoVersions", "tags", "entryScript", "parameters",
        "name_zh", "description_zh", "ghx", "category", "tools", "always_on", "parameterOptions",
    };
    private static readonly Regex JsonNumber = new(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public SkillParseResult Parse(string markdown, string rootDirectory, SkillScope scope = SkillScope.BuiltIn)
    {
        if (markdown is null) return Failure("skill.frontmatterMissing");
        if (markdown.Length > MaxDocumentCharacters) return Failure("skill.tooLarge");
        var start = markdown.StartsWith('\uFEFF') ? 1 : 0;
        var first = ReadLine(markdown, start);
        if (first.Text != "---") return Failure("skill.frontmatterMissing");
        var frontmatterStart = first.Next;
        var position = frontmatterStart;
        while (position < markdown.Length)
        {
            var line = ReadLine(markdown, position);
            if (line.Text == "---")
            {
                if (position - frontmatterStart > MaxFrontmatterCharacters) return Failure("skill.tooLarge");
                return ParseMetadata(markdown[frontmatterStart..position], markdown[line.Next..], rootDirectory, scope);
            }
            if (line.Next - frontmatterStart > MaxFrontmatterCharacters) return Failure("skill.tooLarge");
            position = line.Next;
        }
        return Failure("skill.frontmatterUnclosed");
    }

    private static SkillParseResult ParseMetadata(string frontmatter, string body, string rootDirectory, SkillScope scope)
    {
        try
        {
            using var reader = new StringReader(frontmatter);
            var parser = new Parser(reader);
            parser.Consume<StreamStart>();
            parser.Consume<DocumentStart>();
            var nodeCount = 0;
            var document = ReadNode(parser, 0, ref nodeCount);
            parser.Consume<DocumentEnd>();
            parser.Consume<StreamEnd>();
            if (document is not Dictionary<string, object?> map || map.Keys.Any(key => !Fields.Contains(key)))
                throw new ParseFailure("skill.invalidMetadata");
            Alias(map, "name_zh", "nameZh");
            Alias(map, "description_zh", "descriptionZh");
            var hasGhx = map.ContainsKey("ghx");
            Alias(map, "ghx", "entryScript");
            var mode = String(map, "executionMode");
            var executionMode = mode switch
            {
                "" when !map.ContainsKey("executionMode") => SkillExecutionMode.Prompt,
                "prompt" => SkillExecutionMode.Prompt,
                "python" => SkillExecutionMode.Python,
                "grasshopper" => SkillExecutionMode.Grasshopper,
                _ => throw new ParseFailure("skill.invalidMetadata", "executionMode"),
            };
            if (hasGhx && executionMode != SkillExecutionMode.Grasshopper)
                throw new ParseFailure("skill.invalidMetadata", "ghx");
            IReadOnlyList<SkillParameterMetadata> metadata = [];
            var parameters = map.TryGetValue("parameters", out var schema)
                ? schema is Dictionary<string, object?> schemaMap
                    ? JsonSerializer.SerializeToElement(schemaMap)
                    : schema is List<object?> list
                        ? NormalizeParameters(list, out metadata)
                        : throw new ParseFailure("skill.invalidMetadata", "parameters")
                : JsonSerializer.SerializeToElement(new { type = "object", properties = new { } });
            if (map.TryGetValue("parameterOptions", out var optional))
            {
                // Keep legacy numeric metadata intact; typed enums and toggles are optional
                // controls on the same GH definition, never additional executable content.
                if (executionMode != SkillExecutionMode.Grasshopper || schema is not List<object?> ||
                    optional is not Dictionary<string, object?> options || options.Count is < 1 or > 32)
                    throw new ParseFailure("skill.invalidMetadata", "parameterOptions");
                var properties = parameters.GetProperty("properties").EnumerateObject()
                    .ToDictionary(p => p.Name, p => (object)p.Value.Clone(), StringComparer.Ordinal);
                foreach (var (name, value) in options)
                {
                    if (name.Length is < 1 or > 64 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') ||
                        value is not Dictionary<string, object?> rule || !rule.TryGetValue("type", out var kind) ||
                        kind is not string type || type is not ("string" or "boolean") ||
                        rule.Keys.Any(k => k is not ("type" or "enum")) ||
                        (type == "string" ? rule.GetValueOrDefault("enum") is not List<object?> choices ||
                            choices.Count is < 1 or > 32 || choices.Any(c => c is not string s || string.IsNullOrWhiteSpace(s) || s.Length > 64) ||
                            choices.Distinct().Count() != choices.Count : rule.ContainsKey("enum")))
                        throw new ParseFailure("skill.invalidMetadata", "parameterOptions");
                    if (!properties.TryAdd(name, rule)) throw new ParseFailure("skill.duplicateField", "parameterOptions");
                }
                parameters = JsonSerializer.SerializeToElement(new { type = "object", properties, additionalProperties = false });
            }
            var skill = new SkillDefinition
            {
                Id = String(map, "id"), Name = String(map, "name"), NameZh = String(map, "nameZh"),
                Version = String(map, "version"), SlashCommand = String(map, "slashCommand"),
                Description = String(map, "description"), DescriptionZh = String(map, "descriptionZh"),
                ExecutionMode = executionMode, ReadOnly = Boolean(map, "readOnly"),
                RhinoVersions = Strings(map, "rhinoVersions"), Tags = Strings(map, "tags"),
                Category = map.ContainsKey("category") ? String(map, "category") : "general",
                Tools = Strings(map, "tools"), AlwaysOn = Boolean(map, "always_on"),
                EntryScript = NullableString(map, "entryScript"), Parameters = parameters, ParameterMetadata = metadata,
                BodyMarkdown = body, RootDirectory = rootDirectory ?? "", Scope = scope,
            };
            return new(skill, Array.Empty<SkillValidationError>());
        }
        catch (ParseFailure failure) { return Failure(failure.Code, failure.Field); }
        catch (YamlException) { return Failure("skill.invalidYaml"); }
        catch (JsonException) { return Failure("skill.invalidMetadata"); }
    }

    private static void Alias(Dictionary<string, object?> map, string alias, string canonical)
    {
        if (!map.Remove(alias, out var value)) return;
        if (!map.TryAdd(canonical, value)) throw new ParseFailure("skill.duplicateField", canonical);
    }

    private static JsonElement NormalizeParameters(List<object?> list, out IReadOnlyList<SkillParameterMetadata> metadata)
    {
        const string field = "parameters";
        if (list.Count is < 1 or > 256) throw new ParseFailure("skill.invalidMetadata", field);
        var entries = new List<SkillParameterMetadata>();
        var properties = new Dictionary<string, object>(StringComparer.Ordinal);
        var fields = new HashSet<string>(["name", "label", "label_zh", "min", "max", "step", "default", "unit"], StringComparer.Ordinal);
        foreach (var item in list)
        {
            if (item is not Dictionary<string, object?> entry || entry.Count != fields.Count || entry.Keys.Any(key => !fields.Contains(key)))
                throw new ParseFailure("skill.invalidMetadata", field);
            var name = String(entry, "name");
            var label = String(entry, "label");
            var labelZh = String(entry, "label_zh");
            var unit = String(entry, "unit");
            if (name.Length is < 1 or > 256 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-')) ||
                string.IsNullOrWhiteSpace(label) || label.Length > 256 || string.IsNullOrWhiteSpace(labelZh) || labelZh.Length > 256 ||
                string.IsNullOrWhiteSpace(unit) || unit.Length > 64 || unit.Any(char.IsControl))
                throw new ParseFailure("skill.invalidMetadata", field);
            decimal Number(string key) => entry[key] is JsonElement { ValueKind: JsonValueKind.Number } number && number.TryGetDecimal(out var value)
                ? value : throw new ParseFailure("skill.invalidMetadata", field);
            var min = Number("min"); var max = Number("max"); var step = Number("step"); var initial = Number("default");
            if (min >= max || step <= 0 || initial < min || initial > max)
                throw new ParseFailure("skill.invalidMetadata", field);
            // Decimal arithmetic gives an exact authoring grid without floating-point modulo errors.
            try
            {
                if ((initial - min) % step != 0) throw new ParseFailure("skill.invalidMetadata", field);
            }
            catch (OverflowException) { throw new ParseFailure("skill.invalidMetadata", field); }
            var type = decimal.Truncate(min) == min && decimal.Truncate(max) == max && decimal.Truncate(step) == step ? "integer" : "number";
            if (!properties.TryAdd(name, new { type, title = label, minimum = min, maximum = max }))
                throw new ParseFailure("skill.duplicateField", field);
            entries.Add(new(name, label, labelZh, min, max, step, initial, unit));
        }
        metadata = Array.AsReadOnly(entries.ToArray());
        return JsonSerializer.SerializeToElement(new { type = "object", properties, additionalProperties = false });
    }

    private static object? ReadNode(IParser parser, int depth, ref int nodeCount)
    {
        if (depth > MaximumDepth || ++nodeCount > MaximumNodes) throw new ParseFailure("skill.tooDeep");
        if (parser.Current is AnchorAlias) throw new ParseFailure("skill.unsupportedYaml");
        if (parser.Current is NodeEvent node) CheckFeatures(node);
        switch (parser.Current)
        {
            case Scalar scalar:
                parser.MoveNext();
                return ScalarValue(scalar);
            case SequenceStart:
                parser.MoveNext();
                var sequence = new List<object?>();
                while (parser.Current is not SequenceEnd) sequence.Add(ReadNode(parser, depth + 1, ref nodeCount));
                parser.MoveNext();
                return sequence;
            case MappingStart:
                parser.MoveNext();
                var mapping = new Dictionary<string, object?>(StringComparer.Ordinal);
                while (parser.Current is not MappingEnd)
                {
                    if (++nodeCount > MaximumNodes) throw new ParseFailure("skill.tooDeep");
                    if (parser.Current is not Scalar key) throw new ParseFailure("skill.unsupportedYaml");
                    CheckFeatures(key);
                    parser.MoveNext();
                    if (mapping.ContainsKey(key.Value)) throw new ParseFailure("skill.duplicateField");
                    mapping.Add(key.Value, ReadNode(parser, depth + 1, ref nodeCount));
                }
                parser.MoveNext();
                return mapping;
            default: throw new ParseFailure("skill.unsupportedYaml");
        }
    }

    private static void CheckFeatures(NodeEvent node)
    {
        if (!node.Anchor.IsEmpty || !node.Tag.IsEmpty) throw new ParseFailure("skill.unsupportedYaml");
    }

    private static object? ScalarValue(Scalar scalar)
    {
        if (scalar.Style != ScalarStyle.Plain) return scalar.Value;
        var value = scalar.Value;
        if (value.Length == 0 || value == "~" || value.Equals("null", StringComparison.OrdinalIgnoreCase)) return null;
        if (bool.TryParse(value, out var boolean)) return boolean;
        if (value.Equals(".nan", StringComparison.OrdinalIgnoreCase) ||
            value.TrimStart('+', '-').Equals(".inf", StringComparison.OrdinalIgnoreCase))
            throw new ParseFailure("skill.unsupportedYaml");
        if (!JsonNumber.IsMatch(value)) return value;
        using var document = JsonDocument.Parse(value);
        return document.RootElement.Clone();
    }

    private static string String(IReadOnlyDictionary<string, object?> map, string field) =>
        !map.TryGetValue(field, out var value) ? "" : value is string text ? text : throw new ParseFailure("skill.invalidMetadata", field);

    private static string? NullableString(IReadOnlyDictionary<string, object?> map, string field) =>
        !map.TryGetValue(field, out var value) || value is null ? null : value is string text ? text : throw new ParseFailure("skill.invalidMetadata", field);

    private static bool Boolean(IReadOnlyDictionary<string, object?> map, string field) =>
        !map.TryGetValue(field, out var value) ? false : value is bool boolean ? boolean : throw new ParseFailure("skill.invalidMetadata", field);

    private static IReadOnlyList<string> Strings(IReadOnlyDictionary<string, object?> map, string field)
    {
        if (!map.TryGetValue(field, out var value)) return Array.Empty<string>();
        if (value is not List<object?> sequence || sequence.Any(item => item is not string))
            throw new ParseFailure("skill.invalidMetadata", field);
        return Array.AsReadOnly(sequence.Cast<string>().ToArray());
    }

    private static (string Text, int Next) ReadLine(string document, int start)
    {
        var newline = document.IndexOf('\n', start);
        var end = newline < 0 ? document.Length : newline;
        if (end > start && document[end - 1] == '\r') end--;
        return (document[start..end], newline < 0 ? document.Length : newline + 1);
    }

    private static SkillParseResult Failure(string code, string? field = null) =>
        new(null, Array.AsReadOnly(new[] { new SkillValidationError(code, field) }));

    private sealed class ParseFailure(string code, string? field = null) : Exception
    {
        public string Code { get; } = code;
        public string? Field { get; } = field;
    }
}
