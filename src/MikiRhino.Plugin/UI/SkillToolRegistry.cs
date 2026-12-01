using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Agent.Session;

namespace MikiRhino.Plugin.UI;

/// <summary>Prompt guidance and executable Python/Grasshopper skills share the bound host and safety descriptors.</summary>
internal sealed class SkillToolRegistry(InProcessCadTools core, SkillCatalog catalog, string locale) : IToolRegistry
{
    private readonly SkillActivationRegistry _enabled = new(catalog);
    private readonly IReadOnlyList<SkillToolDescription> _skills = catalog.ToToolDescriptions(locale)
        .Where(tool => tool.ExecutionMode == SkillExecutionMode.Prompt ||
            catalog.Skills.Any(skill => skill.Id == tool.SkillId && skill.ResolvedEntryScriptPath is not null)).ToArray();

    public IReadOnlyList<ToolDescriptor> ListTools() => core.ListTools().Where(tool => _enabled.CanInvoke(tool.Name, false)).Concat(_skills.Select(tool =>
        tool.ExecutionMode switch
        {
            SkillExecutionMode.Python => PythonDispatch(catalog.Skills.Single(skill => skill.Id == tool.SkillId)).ToToolDescriptor(tool.Name, tool.Description, tool.Parameters),
            SkillExecutionMode.Grasshopper => new GhSkillParameterBinder().ToToolDescriptor(catalog.Skills.Single(skill => skill.Id == tool.SkillId), tool.Name, tool.Description, locale),
            _ => new ToolDescriptor(tool.Name, tool.Description, tool.Parameters, ReadOnly: true)
        })).ToArray();

    public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        if (!_enabled.CanInvoke(name, false)) return Task.FromResult(new ToolCallResult(false, PluginI18n.Text("panel.skillUnavailable", locale)));
        var tool = _skills.FirstOrDefault(candidate => candidate.Name == name);
        if (tool is null) return core.InvokeAsync(name, arguments, context);
        if (tool.ExecutionMode == SkillExecutionMode.Prompt) return Task.FromResult(new ToolCallResult(true, tool.Guidance));
        var original = catalog.Skills.Single(skill => skill.Id == tool.SkillId);
        // Validation at catalog load is not sufficient: local files and links may have changed before invocation.
        var validated = new SkillValidator().Validate(original);
        if (!validated.IsValid || validated.Skill?.ResolvedEntryScriptPath is null)
            return Task.FromResult(new ToolCallResult(false, JsonSerializer.Serialize(new
            {
                error = tool.ExecutionMode == SkillExecutionMode.Grasshopper ? GhI18n.Text("gh.skill.path", locale) : HostMessages.Text("host.pythonSkill.unsafePath", locale),
                i18nKey = tool.ExecutionMode == SkillExecutionMode.Grasshopper ? "gh.skill.path" : "host.pythonSkill.unsafePath"
            })));
        if (tool.ExecutionMode == SkillExecutionMode.Grasshopper)
            return core.InvokeGrasshopperSkillAsync(validated.Skill, arguments, context);
        return core.InvokePythonSkillAsync(PythonDispatch(validated.Skill), arguments, context);
    }

    private static PythonSkillDispatch PythonDispatch(SkillDefinition skill) =>
        new(skill.RootDirectory, skill.EntryScript!, skill.ResolvedEntryScriptPath!, skill.ReadOnly);
}
