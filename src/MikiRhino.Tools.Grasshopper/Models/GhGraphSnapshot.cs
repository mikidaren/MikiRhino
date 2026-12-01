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

public sealed record GhComponent(Guid InstanceGuid, Guid TypeGuid, string Name, string NickName, bool Locked = false);
public sealed record GhWire(Guid SourceParameterGuid, Guid TargetParameterGuid, Guid? SourceComponentGuid, Guid TargetComponentGuid);
public enum GhDiagnosticLevel { Warning, Error }
public sealed record GhDiagnostic(Guid? InstanceGuid, GhDiagnosticLevel Level, string Message, string Origin = "runtime");
