using System.Text.Json.Serialization;

namespace MikiRhino.Tools.Ifc.Models;

public sealed record IfcRuntimeFile(string RelativePath, string Sha256, [property: JsonRequired] long Bytes, string License);

/// <summary>The external runtime supplier declares provenance; the plugin verifies every installed byte.</summary>
public sealed record IfcRuntimeManifest(
    int SchemaVersion,
    string RuntimeVersion,
    string LicenseProfile,
    IReadOnlyList<IfcRuntimeFile> Files,
    IReadOnlyList<string> ForbiddenModules,
    string PythonExecutable = "python.exe",
    IReadOnlyList<string>? ModuleSearchPaths = null,
    IReadOnlyList<string>? GeometryKernels = null);
