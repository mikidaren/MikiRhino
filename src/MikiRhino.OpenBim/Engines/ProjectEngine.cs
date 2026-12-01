using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.OpenBim.Models;
using MikiRhino.OpenBim.Localization;
using static MikiRhino.OpenBim.Engines.PolygonGeometry2D;

namespace MikiRhino.OpenBim.Engines;

public static class ProjectEngine
{
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.Strict
    };

    public static BuildingProject Parse(JsonElement value)
    {
        if (!MikiRhino.Host.Abstractions.ToolArgumentValidator.IsValid(value, OpenBimToolDefinitions.ProjectSchema))
            throw OpenBimI18n.Error();
        BuildingProject project;
        try { project = value.Deserialize<BuildingProject>(Json) ?? throw OpenBimI18n.Error(); }
        catch (JsonException) { throw OpenBimI18n.Error(); }
        Validate(project);
        return project;
    }

    public static IEnumerable<IElement> Elements(BuildingProject p) => p.Levels.Cast<IElement>().Concat(p.Grids)
        .Concat(p.ComponentTypes).Concat(p.Spaces).Concat(p.Walls).Concat(p.Openings).Concat(p.Slabs).Concat(p.Stairs).Concat(p.Instances);

    public static void Validate(BuildingProject p)
    {
        static bool Positive(double x) => double.IsFinite(x) && x > Epsilon;
        static bool Segment(Point2 a, Point2 b) => Finite(a) && Finite(b) && Positive(a.Distance(b));
        static void Require(bool valid, string? id = null) { if (!valid) throw OpenBimI18n.Error(id: id); }
        Require(!string.IsNullOrWhiteSpace(p.ProjectId) && !string.IsNullOrWhiteSpace(p.Name) && p.Revision >= 0);
        Require(p.Levels is { Length: > 0 } && p.Grids != null && p.ComponentTypes != null && p.Spaces != null && p.Walls != null
            && p.Openings != null && p.Slabs != null && p.Stairs != null && p.Instances != null);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in Elements(p)) Require(e != null && !string.IsNullOrWhiteSpace(e.Id) && ids.Add(e.Id), e?.Id);
        var levels = p.Levels!.Select(e => e.Id).ToHashSet();
        var types = p.ComponentTypes!.Select(e => e.Id).ToHashSet();
        bool Type(string? id) => id == null || types.Contains(id);
        foreach (var l in p.Levels!) Require(double.IsFinite(l.ElevationM) && IsSimple(l.Envelope), l.Id);
        foreach (var g in p.Grids!) Require(Segment(g.Start, g.End), g.Id);
        foreach (var t in p.ComponentTypes!) Require(Positive(t.WidthM) && Positive(t.DepthM) && Positive(t.HeightM), t.Id);
        foreach (var i in p.Instances!) Require(levels.Contains(i.LevelId) && types.Contains(i.TypeId) && Finite(i.Position) && double.IsFinite(i.RotationDegrees), i.Id);
        foreach (var s in p.Spaces!)
        {
            Require(levels.Contains(s.LevelId) && IsSimple(s.Vertices), s.Id);
            if (s.TargetAreaM2 is { } a) Require(double.IsFinite(a.Min) && double.IsFinite(a.Target) && double.IsFinite(a.Max)
                && a.Min >= 0 && a.Min <= a.Target && a.Target <= a.Max, s.Id);
        }
        foreach (var w in p.Walls!) Require(levels.Contains(w.LevelId) && Segment(w.Start, w.End) && Positive(w.ThicknessM) && Positive(w.HeightM) && Type(w.TypeId), w.Id);
        foreach (var s in p.Slabs!) Require(levels.Contains(s.LevelId) && IsSimple(s.Vertices) && Positive(s.ThicknessM) && Type(s.TypeId), s.Id);
        var walls = p.Walls.ToDictionary(w => w.Id);
        foreach (var o in p.Openings!)
        {
            Require(o.HostWallId != null && walls.TryGetValue(o.HostWallId, out var w) && o.Kind is "door" or "passage" or "window"
                && Positive(o.ClearWidthM) && Positive(o.ClearHeightM) && o.OffsetM >= 0 && o.SillHeightM >= 0
                && o.OffsetM + o.ClearWidthM <= w.Start.Distance(w.End) && o.SillHeightM + o.ClearHeightM <= w.HeightM && Type(o.TypeId), o.Id);
        }
        foreach (var group in p.Openings.GroupBy(o => o.HostWallId))
        {
            var apertures = group.OrderBy(o => o.OffsetM).ToArray();
            for (var i = 0; i < apertures.Length; i++)
                for (var j = i + 1; j < apertures.Length && apertures[j].OffsetM < apertures[i].OffsetM + apertures[i].ClearWidthM; j++)
                    Require(apertures[j].SillHeightM >= apertures[i].SillHeightM + apertures[i].ClearHeightM ||
                        apertures[i].SillHeightM >= apertures[j].SillHeightM + apertures[j].ClearHeightM, apertures[j].Id);
        }
        var spaces = p.Spaces.ToDictionary(s => s.Id);
        foreach (var s in p.Stairs!) Require(levels.Contains(s.FromLevelId) && levels.Contains(s.ToLevelId)
            && Math.Abs(p.Levels.Single(l => l.Id == s.FromLevelId).ElevationM - p.Levels.Single(l => l.Id == s.ToLevelId).ElevationM) > Epsilon && Positive(s.WidthM) && Type(s.TypeId) && s.LandingSpaceIds is { Length: 2 }
            && s.LandingSpaceIds.All(id => id != null) && spaces.TryGetValue(s.LandingSpaceIds[0], out var from) && from.LevelId == s.FromLevelId
            && spaces.TryGetValue(s.LandingSpaceIds[1], out var to) && to.LevelId == s.ToLevelId, s.Id);
    }

    public static ProjectChange ApplyPatch(BuildingProject p, ProjectPatch d)
    {
        if (p.Revision != d.ExpectedRevision) throw OpenBimI18n.Error("openbim.revision");
        var next = p with
        {
            Revision = checked(p.Revision + 1),
            Levels = Merge(p.Levels, d.Levels),
            Grids = Merge(p.Grids, d.Grids),
            ComponentTypes = Merge(p.ComponentTypes, d.ComponentTypes),
            Instances = Merge(p.Instances, d.Instances),
            Spaces = Merge(p.Spaces, d.Spaces),
            Walls = Merge(p.Walls, d.Walls),
            Slabs = Merge(p.Slabs, d.Slabs),
            Openings = Merge(p.Openings, d.Openings),
            Stairs = Merge(p.Stairs, d.Stairs)
        };
        Validate(next);
        return new(next, Affected(p, next));
    }

    private static T[] Merge<T>(T[] source, Delta<T>? delta) where T : IElement
    {
        if (delta == null) return source;
        var map = source.ToDictionary(e => e.Id);
        var changed = new HashSet<string>();
        foreach (var id in delta.Remove ?? [])
            if (string.IsNullOrWhiteSpace(id) || !changed.Add(id) || !map.Remove(id)) throw OpenBimI18n.Error(id: id);
        foreach (var item in delta.Upsert ?? [])
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || !changed.Add(item.Id)) throw OpenBimI18n.Error();
            map[item.Id] = item;
        }
        return map.Values.OrderBy(e => e.Id, StringComparer.Ordinal).ToArray();
    }

    public static string[] Affected(BuildingProject? before, BuildingProject after)
    {
        var old = before == null ? [] : Elements(before).ToDictionary(e => e.Id);
        var current = Elements(after).ToDictionary(e => e.Id);
        var changed = old.Keys.Union(current.Keys).Where(id => !old.TryGetValue(id, out var a) || !current.TryGetValue(id, out var b)
            || JsonSerializer.Serialize((object)a, Json) != JsonSerializer.Serialize((object)b, Json)).ToHashSet();
        var dependents = new Dictionary<string, HashSet<string>>();
        void Edge(string? dependency, string id)
        {
            if (dependency == null) return;
            if (!dependents.TryGetValue(dependency, out var set)) dependents[dependency] = set = [];
            set.Add(id);
        }
        foreach (var p in before == null ? new[] { after } : new[] { before, after })
        {
            foreach (var s in p.Spaces) Edge(s.LevelId, s.Id);
            foreach (var w in p.Walls) { Edge(w.LevelId, w.Id); Edge(w.TypeId, w.Id); }
            foreach (var s in p.Slabs) { Edge(s.LevelId, s.Id); Edge(s.TypeId, s.Id); }
            foreach (var i in p.Instances) { Edge(i.LevelId, i.Id); Edge(i.TypeId, i.Id); }
            foreach (var o in p.Openings) { Edge(o.Id, o.HostWallId); Edge(o.HostWallId, o.Id); Edge(o.TypeId, o.Id); }
            foreach (var s in p.Stairs)
            {
                Edge(s.FromLevelId, s.Id); Edge(s.ToLevelId, s.Id); Edge(s.TypeId, s.Id);
                foreach (var id in s.LandingSpaceIds) Edge(id, s.Id);
            }
        }
        var pending = new Queue<string>(changed);
        while (pending.TryDequeue(out var id))
            if (dependents.TryGetValue(id, out var set))
                foreach (var dependent in set) if (changed.Add(dependent)) pending.Enqueue(dependent);
        return changed.Order(StringComparer.Ordinal).ToArray();
    }

    public static string ComputeCanonicalFingerprint(BuildingProject p)
    {
        static T[] Sort<T>(T[] elements) where T : IElement => elements.OrderBy(e => e.Id, StringComparer.Ordinal).ToArray();
        static Point2[] Ring(Point2[] ring)
        {
            var first = Enumerable.Range(0, ring.Length).MinBy(i => (ring[i].X, ring[i].Y));
            var prev = ring[(first + ring.Length - 1) % ring.Length];
            var next = ring[(first + 1) % ring.Length];
            var step = (next.X, next.Y).CompareTo((prev.X, prev.Y)) <= 0 ? 1 : -1;
            return Enumerable.Range(0, ring.Length).Select(i => ring[(first + i * step + ring.Length) % ring.Length]).ToArray();
        }
        var canonical = p with
        {
            Levels = Sort(p.Levels).Select(l => l with { Envelope = Ring(l.Envelope) }).ToArray(),
            Grids = Sort(p.Grids),
            ComponentTypes = Sort(p.ComponentTypes),
            Instances = Sort(p.Instances),
            Walls = Sort(p.Walls),
            Openings = Sort(p.Openings),
            Slabs = Sort(p.Slabs).Select(s => s with { Vertices = Ring(s.Vertices) }).ToArray(),
            Stairs = Sort(p.Stairs),
            Spaces = Sort(p.Spaces).Select(s => s with { Vertices = Ring(s.Vertices) }).ToArray()
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical, Json)));
    }
}
