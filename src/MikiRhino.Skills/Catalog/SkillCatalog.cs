using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Localization;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Catalog;

public sealed record SkillInvocation(SkillDefinition Skill, string ArgumentText, IReadOnlyDictionary<string, string> Arguments);
public sealed record SkillSlashCommandMetadata(string Id, string SlashCommand, string Name, string Description,
    string NameEn, string NameZh, string DescriptionEn, string DescriptionZh);
public sealed record SkillToolDescription(string Name, string Description, JsonElement Parameters, string Guidance,
    bool ReadOnly, SkillExecutionMode ExecutionMode, string SkillId);

public sealed class SkillCatalog
{
    private readonly IReadOnlyList<SkillDefinition> _skills;
    private readonly IReadOnlyDictionary<string, SkillDefinition> _commands;
    private readonly HashSet<string> _disabled;

    public SkillCatalog(IEnumerable<SkillDefinition> skills, IEnumerable<string>? disabledSkillIds = null)
    {
        ArgumentNullException.ThrowIfNull(skills);
        _disabled = new(disabledSkillIds ?? [], StringComparer.Ordinal);
        var validator = new SkillValidator();
        var accepted = new List<SkillDefinition>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var commands = new Dictionary<string, SkillDefinition>(StringComparer.OrdinalIgnoreCase);
        var toolNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var skill in skills)
        {
            if (skill is null) throw SkillI18n.Error("skill.invalidCatalog");
            var validation = validator.Validate(skill);
            if (!validation.IsValid) throw SkillI18n.Error("skill.invalidCatalog");
            var copy = validation.Skill!;
            // Pinning is a host policy for the shipped audit core, never a permission
            // that a user/project override or optional pack can grant itself.
            copy = copy with { AlwaysOn = copy.AlwaysOn && copy.Scope == SkillScope.BuiltIn &&
                copy.Id == "geometry-audit" && copy.SlashCommand == "/audit" && copy.Category == "core" };
            if (!ids.Add(copy.Id) || !commands.TryAdd(copy.SlashCommand, copy) || !toolNames.Add(ToolName(copy.Id)))
                throw SkillI18n.Error("skill.invalidCatalog");
            accepted.Add(copy);
        }
        _skills = Array.AsReadOnly(accepted.OrderBy(skill => skill.SlashCommand, StringComparer.Ordinal).ToArray());
        _commands = new ReadOnlyDictionary<string, SkillDefinition>(commands);
    }

    public IReadOnlyList<SkillDefinition> Skills => _skills;
    public IReadOnlyList<SkillDefinition> EnabledSkills => Array.AsReadOnly(_skills.Where(skill => IsEnabled(skill.Id)).ToArray());
    public SkillDefinition? GetById(string id) => _skills.FirstOrDefault(skill => skill.Id == id);
    public bool IsEnabled(string id) => GetById(id) is { } skill && (skill.AlwaysOn || !_disabled.Contains(id));

    public SkillDefinition? GetBySlashCommand(string? command) => command is not null &&
        _commands.TryGetValue(command.Trim(), out var skill) && IsEnabled(skill.Id) ? skill : null;

    public IReadOnlyList<SkillDefinition> Search(string? query, string locale = "en")
    {
        return new SkillSearchEngine(this).Search(query, limit: int.MaxValue).Select(match => match.Skill).ToArray();
    }

    public SkillInvocation? ResolveSlashInvocation(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var text = input.TrimStart();
        var end = 0;
        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
        var skill = GetBySlashCommand(text[..end]);
        if (skill is null) return null;
        var argumentText = text[end..].Trim();
        var arguments = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var token in Tokenize(argumentText))
        {
            var separator = token.Value.IndexOf('=');
            if (separator < 0) continue;
            var key = token.Value[..separator];
            var value = token.Value[(separator + 1)..];
            if (key.Length == 0 || !char.IsAsciiLetter(key[0]) ||
                key.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-')) ||
                (value.Length == 0 && !token.QuotedValue) || !arguments.TryAdd(key, value))
                throw SkillI18n.Error("skill.invalidInvocation");
        }
        return new(skill, argumentText, new ReadOnlyDictionary<string, string>(arguments));
    }

    public IReadOnlyList<SkillSlashCommandMetadata> ToSlashCommands(string locale = "en") => Array.AsReadOnly(EnabledSkills.Select(skill =>
        new SkillSlashCommandMetadata(skill.Id, skill.SlashCommand, Localized(skill.Name, skill.NameZh, locale),
            Localized(skill.Description, skill.DescriptionZh, locale), skill.Name, Fallback(skill.NameZh, skill.Name),
            skill.Description, Fallback(skill.DescriptionZh, skill.Description))).ToArray());

    public IReadOnlyList<SkillToolDescription> ToToolDescriptions(string locale = "en") => Array.AsReadOnly(EnabledSkills.Select(skill =>
        new SkillToolDescription(ToolName(skill.Id), Localized(skill.Description, skill.DescriptionZh, locale), skill.Parameters.Clone(),
            skill.BodyMarkdown, skill.ReadOnly, skill.ExecutionMode, skill.Id)).ToArray());

    private static string Localized(string english, string chinese, string locale) => locale == "zh-CN" ? Fallback(chinese, english) : english;
    private static string Fallback(string translated, string english) => string.IsNullOrWhiteSpace(translated) ? english : translated;

    public static string ToolName(string id)
    {
        var name = "skill_" + id.Replace('-', '_');
        return name.Length <= 64 ? name : name[..47] + "_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..16].ToLowerInvariant();
    }

    private static IReadOnlyList<(string Value, bool QuotedValue)> Tokenize(string text)
    {
        var result = new List<(string, bool)>();
        var token = new StringBuilder();
        char? quote = null;
        var quotedValue = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quote.HasValue)
            {
                if (character == quote.Value) quote = null;
                else if (character == '\\' && index + 1 < text.Length && (text[index + 1] == quote.Value || text[index + 1] == '\\'))
                    token.Append(text[++index]);
                else token.Append(character);
            }
            else if (character is '\'' or '"')
            {
                quote = character;
                quotedValue |= token.ToString().Contains('=');
            }
            else if (char.IsWhiteSpace(character))
            {
                if (token.Length > 0) result.Add((token.ToString(), quotedValue));
                token.Clear(); quotedValue = false;
            }
            else token.Append(character);
        }
        if (quote.HasValue) throw SkillI18n.Error("skill.invalidInvocation");
        if (token.Length > 0) result.Add((token.ToString(), quotedValue));
        return result;
    }
}
