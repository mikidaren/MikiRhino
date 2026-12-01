namespace MikiRhino.Tools.Ifc.Models;

public sealed record IfcReadbackResult(bool Success, IReadOnlyDictionary<string, int> EntityCounts,
    bool GeometryVerified, IReadOnlyList<string> Errors, string? ProjectSha256 = null, string? IfcSha256 = null);
