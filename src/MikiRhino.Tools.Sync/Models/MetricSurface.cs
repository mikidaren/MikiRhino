using MikiRhino.Host.Abstractions;

namespace MikiRhino.Tools.Sync.Models;

/// <summary>
/// Populate exactly one area field: AreaM2 is already square metres; AreaDocumentUnitsSquared
/// is converted once using the request's DocumentUnits. ElevationDocumentUnits is never an SI area.
/// Several facade faces may share ObjectId; FaceIndex distinguishes their evidence.
/// </summary>
public sealed record MetricSurface(Guid ObjectId, double? AreaDocumentUnitsSquared = null, double? AreaM2 = null,
    double? ElevationDocumentUnits = null, CadPoint? Normal = null, string? RoleTag = null,
    string? RoleSource = null, string? LayerPath = null, string? MaterialName = null,
    string? OrientationHint = null, string? OrientationSource = null, bool IsValid = true, int FaceIndex = 0);

public sealed record MetricWarning(string Code, string Message, Guid? ObjectId = null);
