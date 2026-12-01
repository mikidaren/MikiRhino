using System.IO.Enumeration;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Sync;
using MikiRhino.Tools.Sync.Engines;
using MikiRhino.Tools.Sync.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

/// <summary>Measures native trimmed boundaries. All area passed to the pure engine is in document units squared.</summary>
internal static class SyncGeometryMetrics
{
    public static GfaReport Gfa(RhinoDoc doc, JsonElement arguments, string locale, CancellationToken token)
    {
        var surfaces = new List<MetricSurface>();
        var unavailable = new List<MetricSurface>();
        var warnings = new List<MetricWarning>();
        var explicitScope = arguments.TryGetProperty("objectIds", out _) || arguments.TryGetProperty("layerPattern", out _);
        foreach (var obj in Scope(doc, arguments, locale))
        {
            token.ThrowIfCancellationRequested();
            var hints = SyncSceneSnapshot.Hints(doc, obj);
            if (!explicitScope && hints.Role != "floor") continue;
            var sample = Floor(obj, hints, doc.ModelAbsoluteTolerance);
            if (sample is not null) surfaces.Add(sample);
            else
            {
                unavailable.Add(Unmeasured(obj, hints));
                warnings.Add(SyncMessages.Warning(obj.Geometry.IsValid ? "sync.metrics.unsupportedGeometry" : "sync.metrics.invalidGeometry", locale, obj.Id));
            }
        }
        var report = ArchitecturalMetricsEngine.ComputeGfa(new(doc.ModelUnitSystem.ToString(), surfaces,
            Number(arguments, "levelBandHeightM", 3), Number(arguments, "originElevationM", 0), locale));
        return report with { Warnings = report.Warnings.Concat(warnings).ToArray(), Evidence = report.Evidence.Concat(unavailable).OrderBy(x => x.ObjectId).ToArray(),
            IsComplete = report.IsComplete && warnings.Count == 0 };
    }

    public static WwrReport Wwr(RhinoDoc doc, JsonElement arguments, string locale, CancellationToken token)
    {
        var samples = new List<MetricSurface>();
        var unavailable = new List<MetricSurface>();
        var warnings = new List<MetricWarning>();
        var gross = Boolean(arguments, "wallAreaIncludesGlazing", true);
        var explicitScope = arguments.TryGetProperty("objectIds", out _) || arguments.TryGetProperty("layerPattern", out _);
        foreach (var obj in Scope(doc, arguments, locale))
        {
            token.ThrowIfCancellationRequested();
            var hints = SyncSceneSnapshot.Hints(doc, obj);
            var wallFilter = Pattern(arguments, "wallLayerPattern");
            var glassFilter = Pattern(arguments, "glazingLayerPattern");
            var wallMatch = wallFilter is not null && Matches(wallFilter, hints.LayerPath);
            var glassMatch = glassFilter is not null && Matches(glassFilter, hints.LayerPath);
            if (wallMatch && glassMatch)
            { unavailable.Add(Unmeasured(obj, hints)); warnings.Add(SyncMessages.Warning("sync.metrics.conflictingRole", locale, obj.Id)); continue; }
            if (wallMatch || glassMatch) hints = hints with { Role = wallMatch ? "wall" : "glazing", Source = wallMatch ? "filter:wallLayerPattern" : "filter:glazingLayerPattern" };
            else if ((hints.Role == "wall" && wallFilter is not null) || (hints.Role == "glazing" && glassFilter is not null)) continue;
            if (hints.Role is not ("wall" or "glazing"))
            {
                if (explicitScope) { unavailable.Add(Unmeasured(obj, hints)); warnings.Add(SyncMessages.Warning("sync.metrics.unknownRole", locale, obj.Id)); }
                continue;
            }
            if (!obj.Geometry.IsValid)
            { unavailable.Add(Unmeasured(obj, hints)); warnings.Add(SyncMessages.Warning("sync.metrics.invalidGeometry", locale, obj.Id)); continue; }
            using var brep = BrepCopy(obj.Geometry);
            if (brep is null)
            { unavailable.Add(Unmeasured(obj, hints)); warnings.Add(SyncMessages.Warning("sync.metrics.unsupportedGeometry", locale, obj.Id)); continue; }
            // A solid's two facade sides cannot both be counted. A user orientation selects the outward face explicitly.
            if (brep.IsSolid && hints.Orientation is null)
            { unavailable.Add(Unmeasured(obj, hints)); warnings.Add(SyncMessages.Warning("sync.metrics.ambiguousFacade", locale, obj.Id)); continue; }
            var before = samples.Count;
            var unsupportedFace = false;
            foreach (var face in brep.Faces)
            {
                if (!face.TryGetPlane(out var plane, doc.ModelAbsoluteTolerance)) { unsupportedFace = true; continue; }
                var normal = face.OrientationIsReversed ? -plane.Normal : plane.Normal;
                var selectedOrientation = ArchitecturalMetricsEngine.Orientation(null, hints.Orientation);
                if (brep.IsSolid && (ArchitecturalMetricsEngine.Orientation(new(normal.X, normal.Y, normal.Z)) != selectedOrientation ||
                    selectedOrientation == "Roof" && normal.Z <= 0)) continue;
                double? area;
                if (hints.Role == "wall" && gross)
                {
                    // The outer boundary retains window AND door holes in the gross facade denominator.
                    using var outline = face.OuterLoop?.To3dCurve();
                    using var mass = outline is { IsClosed: true } ? AreaMassProperties.Compute(outline) : null;
                    area = SyncSceneSnapshot.Finite(mass?.Area);
                }
                else
                {
                    using var trimmed = face.DuplicateFace(false);
                    using var mass = AreaMassProperties.Compute(trimmed);
                    area = SyncSceneSnapshot.Finite(mass?.Area);
                }
                if (area is null) { unsupportedFace = true; continue; }
                samples.Add(Sample(obj, hints, area.Value, null, new(normal.X, normal.Y, normal.Z), face.FaceIndex));
            }
            if (before == samples.Count || unsupportedFace)
            { unavailable.Add(Unmeasured(obj, hints)); warnings.Add(SyncMessages.Warning("sync.metrics.unsupportedGeometry", locale, obj.Id)); }
        }
        var report = ArchitecturalMetricsEngine.ComputeWwr(new(doc.ModelUnitSystem.ToString(), samples,
            Number(arguments, "maxWwrThreshold", 0.45), gross, locale));
        return report with { Warnings = report.Warnings.Concat(warnings).ToArray(), Evidence = report.Evidence.Concat(unavailable).OrderBy(x => x.ObjectId).ThenBy(x => x.FaceIndex).ToArray(),
            IsComplete = report.IsComplete && warnings.Count == 0 };
    }

    private static MetricSurface? Floor(RhinoObject obj, SyncRoleHints hints, double tolerance)
    {
        if (!obj.Geometry.IsValid) return null;
        if (obj.Geometry is Extrusion extrusion)
        {
            var direction = extrusion.PathEnd - extrusion.PathStart;
            if (Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y) > tolerance || Math.Abs(direction.Z) <= tolerance) return null;
            var parameter = extrusion.PathStart.Z >= extrusion.PathEnd.Z ? 0d : 1d;
            var area = 0d; double? elevation = null;
            for (var index = 0; index < extrusion.ProfileCount; index++)
            {
                using var profile = extrusion.Profile3d(index, parameter);
                if (profile is not { IsClosed: true } || !profile.TryGetPlane(out var plane, tolerance) || !Horizontal(plane.Normal)) return null;
                using var mass = AreaMassProperties.Compute(profile);
                if (mass is null || !double.IsFinite(mass.Area)) return null;
                area += index == 0 ? mass.Area : -mass.Area;
                elevation = plane.Origin.Z;
            }
            return area > 0 && double.IsFinite(area) && elevation.HasValue ? Sample(obj, hints, area, elevation, new(0, 0, 1)) : null;
        }
        using var brep = BrepCopy(obj.Geometry);
        if (brep is null) return null;
        var floors = new List<HorizontalFloorFace>();
        foreach (var face in brep.Faces)
        {
            if (!face.TryGetPlane(out var plane, tolerance) || !Horizontal(plane.Normal)) continue;
            using var trimmed = face.DuplicateFace(false);
            using var mass = AreaMassProperties.Compute(trimmed);
            var normal = face.OrientationIsReversed ? -plane.Normal : plane.Normal;
            if (mass is not null && double.IsFinite(mass.Area) && mass.Area > 0)
                floors.Add(new(mass.Area, mass.Centroid.Z, normal.Z > 0));
        }
        var footprint = FloorFootprintSelector.Select(floors, brep.IsSolid, tolerance, brep.GetBoundingBox(true).Max.Z);
        return footprint is null ? null : Sample(obj, hints, footprint.AreaDocumentUnitsSquared, footprint.ElevationDocumentUnits, new(0, 0, 1));
    }

    private static MetricSurface Sample(RhinoObject obj, SyncRoleHints hints, double area, double? elevation, CadPoint normal, int face = 0) =>
        new(obj.Id, AreaDocumentUnitsSquared: area, ElevationDocumentUnits: elevation, Normal: normal,
            RoleTag: hints.Role, RoleSource: hints.Source, LayerPath: hints.LayerPath, MaterialName: hints.Material,
            OrientationHint: hints.Orientation, OrientationSource: hints.OrientationSource ?? "geometry", FaceIndex: face);

    private static MetricSurface Unmeasured(RhinoObject obj, SyncRoleHints hints) => new(obj.Id,
        RoleTag: hints.Role, RoleSource: hints.Source, LayerPath: hints.LayerPath, MaterialName: hints.Material,
        OrientationHint: hints.Orientation, OrientationSource: hints.OrientationSource, IsValid: obj.Geometry.IsValid);

    private static bool Horizontal(Vector3d normal) => normal.Unitize() && Math.Abs(normal.Z) >= 1 - 1e-10;
    private static Brep? BrepCopy(GeometryBase geometry) => geometry switch
    { Brep brep => brep.DuplicateBrep(), Extrusion extrusion => extrusion.ToBrep(), Surface surface => surface.ToBrep(), _ => null };
    private static IEnumerable<RhinoObject> Scope(RhinoDoc doc, JsonElement arguments, string locale)
    {
        var all = RhinoCadHost.Objects(doc).Where(x => !x.IsInstanceDefinitionGeometry).ToArray();
        if (arguments.TryGetProperty("objectIds", out var ids))
        {
            var selected = ids.EnumerateArray().Select(x => Guid.Parse(x.GetString()!)).ToHashSet();
            if (selected.Except(all.Select(x => x.Id)).Any()) throw HostMessages.Error("host.objectMissing", locale);
            all = all.Where(x => selected.Contains(x.Id)).ToArray();
        }
        var pattern = Pattern(arguments, "layerPattern");
        return all.Where(x => pattern is null || Matches(pattern, doc.Layers[x.Attributes.LayerIndex]?.FullPath ?? "")).OrderBy(x => x.Id);
    }

    public static bool Boolean(JsonElement args, string name, bool fallback) => args.TryGetProperty(name, out var value) ? value.GetBoolean() : fallback;
    private static double Number(JsonElement args, string name, double fallback) => args.TryGetProperty(name, out var value) ? value.GetDouble() : fallback;
    private static string? Pattern(JsonElement args, string name) => args.TryGetProperty(name, out var value) ? value.GetString() : null;
    private static bool Matches(string pattern, string name) => FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true);
}
