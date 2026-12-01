namespace MikiRhino.Tools.Grasshopper.Models;

public sealed record GhGraphSnapshot(
    string DocumentName,
    IReadOnlyList<GhComponent> Components,
    IReadOnlyList<GhWire> Wires,
    IReadOnlyList<GhParameterControl> Parameters,
    IReadOnlyList<GhDiagnostic> Diagnostics,
    Guid? DocumentId = null,
    string? RuntimeId = null,
    string? DefinitionPath = null,
    bool RuntimeDiagnosticsAvailable = false);

public enum GhComponentHealth { Ok, Warning, Error }
public sealed record GhComponent(Guid InstanceGuid, Guid TypeGuid, string Name, string NickName, bool Locked = false,
    string? StageId = null, string? StageTitle = null, double? X = null, double? Y = null,
    double? SolveTimeMs = null, GhComponentHealth Health = GhComponentHealth.Ok,
    IReadOnlyList<string>? OutputTreeBadges = null, IReadOnlyList<string>? UpstreamNodeIds = null);
public sealed record GhWire(Guid SourceParameterGuid, Guid TargetParameterGuid, Guid? SourceComponentGuid, Guid TargetComponentGuid,
    GhTreeModifier TreeModifier = GhTreeModifier.None);
public enum GhDiagnosticLevel { Warning, Error }
public sealed record GhDiagnostic(Guid? InstanceGuid, GhDiagnosticLevel Level, string Message, string Origin = "runtime");
