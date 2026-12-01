namespace MikiRhino.Tools.Ifc.Models;

public sealed record IfcRuntimeStatus(bool Available, bool Validated, string DiagnosticKey,
    string? RuntimeRoot = null, string? PythonExePath = null, string? ManifestSha256 = null,
    IReadOnlyList<string>? ModuleSearchPaths = null);
