namespace MikiRhino.Tools.Ifc.Models;

public sealed record IfcExportPlan(string OutputIfcPath, string ProjectJsonPath, IReadOnlyList<string> PythonArguments,
    string PythonExePath, string TemporaryIfcPath, string RuntimeRoot, string ManifestSha256, string? ExistingSha256);

public sealed record IfcArtifact(string Path, long Bytes, string Sha256, bool CadUndoable = false);
