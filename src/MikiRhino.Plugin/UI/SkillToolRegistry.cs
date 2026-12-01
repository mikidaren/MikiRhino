using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Plugin.UI;

/// <summary>Prompt skills supply guidance; validated local Python skills execute through the bound CAD host.</summary>
internal sealed class SkillToolRegistry(InProcessCadTools core, SkillCatalog catalog, string locale) : IToolRegistry
{
    private readonly IReadOnlyList<SkillToolDescription> _skills = catalog.ToToolDescriptions(locale)
        .Where(tool => tool.ExecutionMode != SkillExecutionMode.Python ||
            catalog.Skills.Any(skill => skill.Id == tool.SkillId && skill.ResolvedEntryScriptPath is not null)).ToArray();

    public IReadOnlyList<ToolDescriptor> ListTools() => core.ListTools().Concat(_skills.Select(tool =>
        tool.ExecutionMode == SkillExecutionMode.Python
            ? PythonDispatch(catalog.Skills.Single(skill => skill.Id == tool.SkillId)).ToToolDescriptor(tool.Name, tool.Description, tool.Parameters)
            : new ToolDescriptor(tool.Name, tool.Description, tool.Parameters, ReadOnly: true))).ToArray();

    public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var tool = _skills.FirstOrDefault(candidate => candidate.Name == name);
        if (tool is null) return core.InvokeAsync(name, arguments, context);
        if (tool.ExecutionMode != SkillExecutionMode.Python) return Task.FromResult(new ToolCallResult(true, tool.Guidance));
        var original = catalog.Skills.Single(skill => skill.Id == tool.SkillId);
        // Validation at catalog load is not sufficient: local files and links may have changed before invocation.
        var validated = new SkillValidator().Validate(original);
        if (!validated.IsValid || validated.Skill?.ResolvedEntryScriptPath is null)
            return Task.FromResult(new ToolCallResult(false, JsonSerializer.Serialize(new
            {
                error = HostMessages.Text("host.pythonSkill.unsafePath", locale), i18nKey = "host.pythonSkill.unsafePath"
            })));
        return core.InvokePythonSkillAsync(PythonDispatch(validated.Skill), arguments, context);
    }

    private static PythonSkillDispatch PythonDispatch(SkillDefinition skill) =>
        new(skill.RootDirectory, skill.EntryScript!, skill.ResolvedEntryScriptPath!, skill.ReadOnly);
}
