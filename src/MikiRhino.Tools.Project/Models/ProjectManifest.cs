using System.Text.Json.Serialization;

namespace MikiRhino.Tools.Project.Models;

[JsonConverter(typeof(JsonStringEnumConverter<LinkKind>))]
public enum LinkKind { Model3dm, ReferenceImage }
public sealed record LinkedFileEntry(string Id, string RelativePath, LinkKind Kind, string RoleNote, DateTimeOffset AddedUtc);
public sealed record ProjectManifest(string ProjectName, LinkedFileEntry[] Links, string Notes)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ProjectBrainState? Brain { get; init; }
}
