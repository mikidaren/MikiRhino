using System.Text.Json.Serialization;

namespace MikiRhino.Tools.Project.Models;

[JsonConverter(typeof(JsonStringEnumConverter<ProjectKnowledgeKind>))]
public enum ProjectKnowledgeKind { UserRequirement, AiAssumption, ConfirmedDecision, ComputedObservation }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProjectBrainEntry(Guid Id, string Key, ProjectKnowledgeKind Kind, string Label,
    string Value, string Unit, string Source, string? Document, DateTimeOffset RecordedUtc, int Revision,
    Guid[] Supersedes)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectNumericConstraint? Constraint { get; init; }
    public override string ToString() => nameof(ProjectBrainEntry) + " { Content = [REDACTED] }";
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProjectBrainState(int SchemaVersion, Guid ProjectId, int Revision, string[] Documents,
    ProjectBrainEntry[] Entries);

public sealed record ProjectBrainDraft(string Key, ProjectKnowledgeKind Kind, string Label, string Value,
    string Unit, string Source, bool DocumentScoped, Guid[] Supersedes)
{
    public ProjectNumericConstraint? Constraint { get; init; }
}

public sealed record ProjectBrainWriteResult(Guid ProjectId, int Revision, Guid? EntryId = null);
public sealed record ProjectBrainContext(Guid ProjectId, int Revision, ProjectBrainEntry[] Entries,
    string[] ConflictKeys, bool Truncated, bool Available = true);
