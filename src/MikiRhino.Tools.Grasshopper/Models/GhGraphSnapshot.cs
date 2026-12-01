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
    bool RuntimeDiagnosticsAvailable = false,
    IReadOnlyList<GhCanvasGroup>? Groups = null);

public sealed record GhCanvasGroup(Guid InstanceGuid, string NickName, IReadOnlyList<Guid> Members, GhNodeBounds? Bounds = null, int? Argb = null);

public enum GhComponentHealth { Ok, Warning, Error }
public sealed record GhComponent(Guid InstanceGuid, Guid TypeGuid, string Name, string NickName, bool Locked = false,
    string? StageId = null, string? StageTitle = null, double? X = null, double? Y = null,
    double? SolveTimeMs = null, GhComponentHealth Health = GhComponentHealth.Ok,
    IReadOnlyList<string>? OutputTreeBadges = null, IReadOnlyList<string>? UpstreamNodeIds = null,
    double? Width = null, double? Height = null, double? PivotX = null, double? PivotY = null);
public sealed record GhWire(Guid SourceParameterGuid, Guid TargetParameterGuid, Guid? SourceComponentGuid, Guid TargetComponentGuid,
    GhTreeModifier TreeModifier = GhTreeModifier.None, string? TargetPortName = null);
public enum GhDiagnosticLevel { Warning, Error }
public sealed record GhDiagnostic(Guid? InstanceGuid, GhDiagnosticLevel Level, string Message, string Origin = "runtime");
