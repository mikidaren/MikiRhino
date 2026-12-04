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

    public bool CanInvoke(string name, bool progressive) => CoreTools.Contains(name) || IsMetaTool(name) || name is "set_design_basis" or "update_project_plan" or "resolve_failure" or "project_brain_initialize" or "project_brain_add_documents" or "project_brain_record" or "project_brain_query" or "project_brain_verify" ||
        (_owners.TryGetValue(name, out var owners) &&
            owners.Any(skill => _catalog.IsEnabled(skill.Id) && (!progressive || IsActive(skill.Id))));

    public IReadOnlyList<ToolDescriptor> Filter(IReadOnlyList<ToolDescriptor> tools, bool progressive, string locale) =>
        tools.Where(tool => CanInvoke(tool.Name, progressive)).Concat(progressive ? MetaTools(locale) : []).ToArray();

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
        var id = arguments.GetProperty("skillId").GetString()!;
        if (!Activate(id)) return new(false, AgentI18n.Text("session.skillUnavailable", locale));
        var skill = _catalog.GetById(id)!;
        return new(true, JsonSerializer.Serialize(new { id, guidance = skill.BodyMarkdown,
            tools = skill.Tools.Append(SkillCatalog.ToolName(skill.Id)).Distinct(StringComparer.Ordinal).ToArray() }));
    }

    private static IReadOnlyList<ToolDescriptor> MetaTools(string locale) =>
    [
        new("find_skills", AgentI18n.Text("session.findSkillsTool", locale), JsonSerializer.Deserialize<JsonElement>("""
            {"type":"object","properties":{"query":{"type":"string","maxLength":512},"category":{"type":"string","minLength":1,"maxLength":64},"limit":{"type":"integer","minimum":1,"maximum":50}},"required":["query"],"additionalProperties":false}
            """), ReadOnly: true),
        new("activate_skill", AgentI18n.Text("session.activateSkillTool", locale), JsonSerializer.Deserialize<JsonElement>("""
            {"type":"object","properties":{"skillId":{"type":"string","minLength":1,"maxLength":64}},"required":["skillId"],"additionalProperties":false}
            """), ReadOnly: true)
    ];
}
