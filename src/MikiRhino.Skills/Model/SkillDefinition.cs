using System.Text.Json;

namespace MikiRhino.Skills.Model;

public sealed record SkillDefinition
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string NameZh { get; init; } = "";
    public string Version { get; init; } = "";
    public string SlashCommand { get; init; } = "";
    public string Description { get; init; } = "";
    public string DescriptionZh { get; init; } = "";
    public SkillExecutionMode ExecutionMode { get; init; }
    public bool ReadOnly { get; init; }
    public IReadOnlyList<string> RhinoVersions { get; init; } = [];
    public IReadOnlyList<string> Tags { get; init; } = [];
    public string Category { get; init; } = "general";
    public IReadOnlyList<string> Tools { get; init; } = [];
    public bool AlwaysOn { get; init; }
    public string? EntryScript { get; init; }
    public JsonElement Parameters { get; init; } = JsonSerializer.SerializeToElement(new { type = "object", properties = new { } });
    public IReadOnlyList<SkillParameterMetadata> ParameterMetadata { get; init; } = [];
    public string BodyMarkdown { get; init; } = "";
    public string RootDirectory { get; init; } = "";
    public string? ResolvedEntryScriptPath { get; init; }
    public SkillScope Scope { get; init; }
}
