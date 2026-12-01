using System.Text.Json;

namespace MikiRhino.Tools.Grasshopper.Models;

public sealed record GhParameterRequest(string Target, JsonElement RequestedValue);
public sealed record GhParameterPatch(
    string Target,
    JsonElement RequestedValue,
    bool ClampedOrValid,
    string Reason,
    string ReasonKey,
    Guid? InstanceGuid = null,
    JsonElement? Value = null);

public sealed record GhSkillBinding(string DefinitionPath, IReadOnlyList<GhParameterPatch> Patches, bool ReadOnly);
