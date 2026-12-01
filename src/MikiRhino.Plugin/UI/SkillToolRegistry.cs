using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Catalog;

namespace MikiRhino.Plugin.UI;

/// <summary>Skills in this milestone supply guidance. Script and Grasshopper adapters are intentionally not executed.</summary>
internal sealed class SkillToolRegistry(IToolRegistry core, SkillCatalog catalog, string locale) : IToolRegistry
{
    private readonly IReadOnlyList<SkillToolDescription> _skills = catalog.ToToolDescriptions(locale);

    public IReadOnlyList<ToolDescriptor> ListTools() => core.ListTools().Concat(_skills.Select(skill =>
        new ToolDescriptor(skill.Name, skill.Description, skill.Parameters, ReadOnly: true))).ToArray();

    public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        var skill = _skills.FirstOrDefault(candidate => candidate.Name == name);
        return skill is null ? core.InvokeAsync(name, arguments, context) : Task.FromResult(new ToolCallResult(true, skill.Guidance));
    }
}
