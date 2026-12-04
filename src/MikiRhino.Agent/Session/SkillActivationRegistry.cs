using System.Text.Json;
using MikiRhino.Agent.Localization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Model;

namespace MikiRhino.Agent.Session;

/// <summary>Per-conversation activation. Disabled skills never grant a tool, even by guessed name.</summary>
public sealed class SkillActivationRegistry
{
    private readonly SkillCatalog _catalog;
    private readonly Dictionary<string, SkillDefinition[]> _owners;
    private readonly HashSet<string> _active = new(StringComparer.Ordinal);
    private static readonly HashSet<string> CoreTools = InProcessToolDefinitions.All.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);

    public SkillActivationRegistry(SkillCatalog catalog)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _owners = catalog.Skills.SelectMany(skill => skill.Tools.Append(SkillCatalog.ToolName(skill.Id))
                .Select(name => (name, skill))).GroupBy(row => row.name, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Select(row => row.skill).ToArray(), StringComparer.Ordinal);
        Reset();
    }

    public bool IsActive(string id) => _catalog.IsEnabled(id) && _active.Contains(id);
    public bool Activate(string id)
    {
        if (!_catalog.IsEnabled(id)) return false;
        _active.Add(id);
        return true;
    }

    public void Reset()
    {
        _active.Clear();
        foreach (var skill in _catalog.EnabledSkills.Where(skill => skill.AlwaysOn)) _active.Add(skill.Id);
    }

    public bool CanInvoke(string name, bool progressive) => CoreTools.Contains(name) || IsMetaTool(name) || name is "set_design_basis" or "update_project_plan" or "resolve_failure" ||
        (_owners.TryGetValue(name, out var owners) &&
            owners.Any(skill => _catalog.IsEnabled(skill.Id) && (!progressive || IsActive(skill.Id))));

    public IReadOnlyList<ToolDescriptor> Filter(IReadOnlyList<ToolDescriptor> tools, bool progressive, string locale) =>
        tools.Where(tool => CanInvoke(tool.Name, progressive)).Concat(progressive ? MetaTools(locale) : []).ToArray();

    internal string BuildPromptIndex()
    {
        static string Compact(string value, int limit)
        {
            var clean = string.Join(" ", new string(value.Select(c => char.IsControl(c) || c == '|' ? ' ' : c).ToArray())
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            return clean.Length <= limit ? clean : clean[..limit];
        }

        return string.Join("\n", _catalog.EnabledSkills.OrderBy(skill => skill.Id, StringComparer.Ordinal).Select(skill =>
            $"{skill.Id} | {skill.SlashCommand} | {Compact(skill.Name, 80)} / {Compact(skill.NameZh, 80)} | " +
            Compact(string.Join(", ", skill.Tags.Take(12)), 180)));
    }

    public static bool IsMetaTool(string name) => name is "find_skills" or "activate_skill";

    public ToolCallResult Invoke(string name, JsonElement arguments, string locale)
    {
        var descriptor = MetaTools(locale).SingleOrDefault(tool => tool.Name == name);
        if (descriptor is null || !ToolArgumentValidator.IsValid(arguments, descriptor.Parameters))
            return new(false, AgentI18n.Text("session.invalidArguments", locale));
        if (name == "find_skills")
        {
            var category = arguments.TryGetProperty("category", out var c) ? c.GetString() : null;
            var limit = arguments.TryGetProperty("limit", out var l) ? l.GetInt32() : 10;
            var matches = new SkillSearchEngine(_catalog).Search(arguments.GetProperty("query").GetString(), category, limit);
            return new(true, JsonSerializer.Serialize(matches.Select(match => new
            {
                id = match.Skill.Id, slashCommand = match.Skill.SlashCommand,
                name = locale == "zh-CN" && match.Skill.NameZh.Length > 0 ? match.Skill.NameZh : match.Skill.Name,
                description = locale == "zh-CN" && match.Skill.DescriptionZh.Length > 0 ? match.Skill.DescriptionZh : match.Skill.Description,
                category = match.Skill.Category, tools = match.Skill.Tools, isActive = IsActive(match.Skill.Id)
            })));
        }
        var single = arguments.TryGetProperty("skillId", out var singleId);
        var ids = single ? new[] { singleId.GetString()! } :
            arguments.GetProperty("skillIds").EnumerateArray().Select(item => item.GetString()!).ToArray();
        // Validate the whole batch before granting anything.
        if (ids.Any(id => !_catalog.IsEnabled(id))) return new(false, AgentI18n.Text("session.skillUnavailable", locale));
        foreach (var id in ids) Activate(id);
        var activated = ids.Select(id => DescribeActivation(_catalog.GetById(id)!)).ToArray();
        return new(true, JsonSerializer.Serialize(single ? activated[0] : new { skills = activated }));
    }

    private static object DescribeActivation(SkillDefinition skill) => new
    {
        id = skill.Id, guidance = skill.BodyMarkdown,
        tools = skill.Tools.Append(SkillCatalog.ToolName(skill.Id)).Distinct(StringComparer.Ordinal).ToArray()
    };

    private static IReadOnlyList<ToolDescriptor> MetaTools(string locale) =>
    [
        new("find_skills", AgentI18n.Text("session.findSkillsTool", locale), JsonSerializer.Deserialize<JsonElement>("""
            {"type":"object","properties":{"query":{"type":"string","maxLength":512},"category":{"type":"string","minLength":1,"maxLength":64},"limit":{"type":"integer","minimum":1,"maximum":50}},"required":["query"],"additionalProperties":false}
            """), ReadOnly: true),
        new("activate_skill", AgentI18n.Text("session.activateSkillTool", locale), JsonSerializer.Deserialize<JsonElement>("""
            {"type":"object","properties":{"skillId":{"type":"string","minLength":1,"maxLength":64},"skillIds":{"type":"array","minItems":1,"maxItems":12,"uniqueItems":true,"items":{"type":"string","minLength":1,"maxLength":64}}},"oneOf":[{"required":["skillId"]},{"required":["skillIds"]}],"additionalProperties":false}
            """), ReadOnly: true)
    ];
}
