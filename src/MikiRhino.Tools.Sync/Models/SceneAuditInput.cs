using MikiRhino.Host.Abstractions;

namespace MikiRhino.Tools.Sync.Models;

/// <summary>Lengths and bounding volumes use document units. AreaM2, when present, is already SI.</summary>
public sealed record SceneAuditInput(uint DocumentSerial, string Units, double Tolerance,
    IReadOnlyList<SceneLayer> Layers, IReadOnlyList<SceneObject> Objects, IReadOnlyList<SceneBlock> Blocks,
    string SourceFingerprint = "");

public sealed record SceneLayer(Guid Id, string Name, string FullPath, Guid ParentId = default,
    bool IsCurrent = false, bool IsReference = false, string PropertiesSignature = "");

public sealed record SceneObject(Guid Id, string Name, Guid LayerId, string LayerPath, string ObjectType,
    bool IsValid = true, int NakedEdgeCount = 0, double? BoundingBoxVolume = null,
    double? BoundingBoxDiagonal = null, Guid? BlockId = null, double? AreaM2 = null,
    CadPoint? Normal = null, string? RoleTag = null, bool CanModify = true, bool IsDefinitionObject = false,
    string GeometrySignature = "", string AttributesSignature = "", string? RoleSource = null,
    string? MaterialName = null, string? OrientationHint = null);

/// <summary>Signatures include definition-local geometry, nested transforms and member attributes, not display names.</summary>
public sealed record SceneBlock(Guid Id, string Name, string GeometrySignature, bool CanModify = true,
    IReadOnlyList<Guid>? ReferencedDefinitionIds = null, IReadOnlyList<Guid>? InstanceObjectIds = null);
