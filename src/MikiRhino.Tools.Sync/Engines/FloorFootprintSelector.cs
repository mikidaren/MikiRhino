using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Tools.Sync.Engines;

/// <summary>Selects a single level footprint from native horizontal face measurements without referencing RhinoCommon.</summary>
public static class FloorFootprintSelector
{
    public static FloorFootprint? Select(IReadOnlyList<HorizontalFloorFace> faces, bool isSolid,
        double toleranceDocumentUnits, double maximumElevationDocumentUnits)
    {
        // A solid's downward bottom is not a floor; every upward horizontal face must belong to one level.
        // Reject stepped solids instead of silently returning only their highest terrace.
        var floors = faces.Where(x => !isSolid || x.FacesUpward).ToArray();
        if (floors.Length == 0) return null;
        var topZ = floors.Max(x => x.ElevationDocumentUnits);
        if (floors.Any(x => Math.Abs(x.ElevationDocumentUnits - topZ) > toleranceDocumentUnits)) return null;
        if (isSolid && Math.Abs(maximumElevationDocumentUnits - topZ) > toleranceDocumentUnits) return null;
        var total = floors.Sum(x => x.AreaDocumentUnitsSquared);
        return double.IsFinite(total) ? new(total, topZ) : null;
    }
}
