namespace MikiRhino.Host.Abstractions;

public sealed record CadPoint(double X, double Y, double Z);
public sealed record CadBoundingBox(CadPoint Min, CadPoint Max);
public sealed record CadLayer(Guid Id, string Name, string FullPath, Guid ParentId, bool Visible, bool Locked);
public sealed record CadObjectSummary(Guid Id, string Name, string GeometryType, Guid LayerId, bool Selected, CadBoundingBox? Bounds);
public sealed record GeometryInspection(Guid ObjectId, string GeometryType, bool IsValid, bool? IsClosed, bool? IsSolid,
    double? Length, double? Area, double? Volume, CadBoundingBox? Bounds, string Units, double Tolerance);

/// <summary>Every operation is bound to DocumentSerial and must verify the active document before accessing it.</summary>
public interface ICadHost
{
    uint DocumentSerial { get; }
    DocumentSnapshot GetSnapshot();
    IReadOnlyList<CadLayer> ListLayers();
    IReadOnlyList<CadObjectSummary> ListObjects(bool selectedOnly = false);
    GeometryInspection InspectGeometry(Guid objectId);
    void SelectObjects(IReadOnlyList<Guid> objectIds);
    void ZoomToObjects(IReadOnlyList<Guid> objectIds);
    string CaptureViewportBase64(int width = 1280, int height = 720);
    ITransactionScope BeginTransaction(string description);
}
