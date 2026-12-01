namespace MikiRhino.Tools.Sync.Models;

/// <summary>Measured horizontal trimmed face in raw document units; orientation includes the native face reversal.</summary>
public sealed record HorizontalFloorFace(double AreaDocumentUnitsSquared, double ElevationDocumentUnits, bool FacesUpward);
public sealed record FloorFootprint(double AreaDocumentUnitsSquared, double ElevationDocumentUnits);
