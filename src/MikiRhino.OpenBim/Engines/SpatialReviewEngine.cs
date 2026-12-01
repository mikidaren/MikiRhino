using MikiRhino.OpenBim.Localization;
using MikiRhino.OpenBim.Models;
using static MikiRhino.OpenBim.Engines.PolygonGeometry2D;

namespace MikiRhino.OpenBim.Engines;

public static class SpatialReviewEngine
{
    public static SpatialReviewReport Review(BuildingProject p, string locale = "en")
    {
        ProjectEngine.Validate(p);
        var areas = new List<Finding>();
        var overlaps = new List<Finding>();
        var openings = new List<Finding>();
        var circulation = new List<Finding>();
        var graph = p.Spaces.ToDictionary(s => s.Id, _ => new HashSet<string>());
        void Link(string a, string b) { graph[a].Add(b); graph[b].Add(a); }
        foreach (var level in p.Levels.OrderBy(l => l.Id, StringComparer.Ordinal))
        {
            var spaces = p.Spaces.Where(s => s.LevelId == level.Id).OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();
            for (var i = 0; i < spaces.Length; i++)
            {
                var s = spaces[i];
                var area = Area(s.Vertices);
                if (s.TargetAreaM2 is { } goal && (area < goal.Min - Epsilon || area > goal.Max + Epsilon))
                    areas.Add(new("space.area", [s.Id], area));
                if (area - OverlapArea(s.Vertices, level.Envelope) > Epsilon)
                    overlaps.Add(new("space.outsideEnvelope", [s.Id, level.Id]));
                foreach (var other in spaces.Skip(i + 1))
                {
                    var shared = OverlapArea(s.Vertices, other.Vertices);
                    if (shared > Epsilon) overlaps.Add(new("space.overlap", [s.Id, other.Id], shared));
                }
            }
            var walls = p.Walls.Where(w => w.LevelId == level.Id).OrderBy(w => w.Id, StringComparer.Ordinal).ToArray();
            for (var i = 0; i < walls.Length; i++)
            {
                var w = walls[i];
                foreach (var other in walls.Skip(i + 1))
                    if (Clashes(w, other)) overlaps.Add(new("wall.clash", [w.Id, other.Id]));
                foreach (var o in p.Openings.Where(o => o.HostWallId == w.Id).OrderBy(o => o.Id, StringComparer.Ordinal))
                {
                    if (o.Kind == "window") continue;
                    if (o.ClearWidthM < 0.60 || o.ClearHeightM < 1.80 || o.SillHeightM > Epsilon)
                    {
                        openings.Add(new("opening.impassable", [o.Id]));
                        continue;
                    }
                    var along = (w.End - w.Start) * (1 / w.Start.Distance(w.End));
                    var gaps = ClearIntervals(w, o, along, walls, p.Openings);
                    var remaining = gaps.Select(g => g.End - g.Start).DefaultIfEmpty().Max();
                    if (remaining < 0.60 - Epsilon)
                    {
                        openings.Add(new("opening.obstructed", [o.Id], remaining));
                        continue;
                    }
                    if (!ConnectThreshold(w, o, along, gaps, spaces, Link))
                        openings.Add(new("opening.disconnected", [o.Id]));
                }
            }
        }
        foreach (var s in p.Stairs.OrderBy(s => s.Id, StringComparer.Ordinal))
            Link(s.LandingSpaceIds[0], s.LandingSpaceIds[1]);
        var seen = p.Spaces.Where(s => s.IsEntry).Select(s => s.Id).ToHashSet();
        var queue = new Queue<string>(seen);
        while (queue.TryDequeue(out var id))
            foreach (var neighbor in graph[id]) if (seen.Add(neighbor)) queue.Enqueue(neighbor);
        foreach (var s in p.Spaces.Where(s => !seen.Contains(s.Id)).OrderBy(s => s.Id, StringComparer.Ordinal))
            circulation.Add(new("space.unreachable", [s.Id]));
        var failing = areas.Concat(overlaps).Concat(openings).Concat(circulation).SelectMany(f => f.ElementIds).Distinct().Order(StringComparer.Ordinal).ToArray();
        return new(failing.Length == 0, ProjectEngine.ComputeCanonicalFingerprint(p), areas.ToArray(), overlaps.ToArray(), openings.ToArray(),
            circulation.ToArray(), failing, OpenBimI18n.Text("openbim.disclaimer", locale));
    }

    // Each side changes room membership only at polygon-boundary crossings.
    // Accumulate contiguous clear width for the same room pair on both sides.
    private static bool ConnectThreshold(WallSegment wall, Opening opening, Point2 along,
        List<(double Start, double End)> gaps, SpacePolygon[] spaces, Action<string, string> link)
    {
        var origin = wall.Start + along * opening.OffsetM;
        var normal = new Point2(-along.Y, along.X);
        var faceOffset = wall.ThicknessM / 2 + Epsilon;
        var cuts = new SortedSet<double>();
        foreach (var room in spaces)
            foreach (var (a, b) in Edges(room.Vertices))
                foreach (var face in new[] { faceOffset, -faceOffset })
                {
                    var ay = Dot(a - origin, normal) - face;
                    var by = Dot(b - origin, normal) - face;
                    if (ay == 0) cuts.Add(Dot(a - origin, along));
                    if ((ay > 0) != (by > 0))
                        cuts.Add(Dot(a - origin + (b - a) * (ay / (ay - by)), along));
                }

        SpacePolygon[] Side(double x, double offset) => spaces.Where(s =>
            PointInPolygon(origin + along * x + normal * offset, s.Vertices)).ToArray();
        bool connected = false;
        foreach (var (start, end) in gaps)
        {
            (string?, string?) previous = default;
            double width = 0, left = start;
            foreach (var right in cuts.GetViewBetween(start, end).Where(c => c > start && c < end).Append(end))
            {
                var plus = Side((left + right) / 2, faceOffset);
                var minus = Side((left + right) / 2, -faceOffset);
                var pair = (plus.FirstOrDefault()?.Id, minus.FirstOrDefault()?.Id);
                var valid = plus.Length <= 1 && minus.Length <= 1 && pair.Item1 != pair.Item2 &&
                    (plus.Length == 1 && minus.Length == 1 || plus.Concat(minus).Any(s => s.IsEntry));
                width = valid ? (pair == previous ? width : 0) + right - left : 0;
                if (width >= 0.60 - Epsilon)
                {
                    connected = true;
                    if (pair is (string a, string b)) link(a, b);
                }
                previous = pair;
                left = right;
            }
        }
        return connected;
    }

    // Clip each obstructing wall footprint to the host thickness; its projection onto
    // the door axis then gives the blocked part of the clear opening.
    private static List<(double Start, double End)> ClearIntervals(WallSegment host, Opening opening, Point2 along, WallSegment[] walls, Opening[] openings)
    {
        var normal = new Point2(-along.Y, along.X);
        var origin = host.Start + along * opening.OffsetM;
        var blocked = new List<(double Start, double End)>();
        foreach (var wall in walls.Where(w => w.Id != host.Id))
        {
            var length = wall.Start.Distance(wall.End);
            var axis = (wall.End - wall.Start) * (1 / length);
            double cursor = 0;
            void Block(double start, double end)
            {
                if (end - start <= Epsilon) return;
                var footprint = WallFootprint(wall with { Start = wall.Start + axis * start, End = wall.Start + axis * end });
                var local = footprint.Select(p => new Point2(Dot(p - origin, along), Dot(p - origin, normal))).ToArray();
                local = Clip(local, host.ThicknessM / 2, 1);
                local = Clip(local, host.ThicknessM / 2, -1);
                if (local.Length < 3 || Area(local) <= Epsilon) return;
                var a = Math.Max(0, local.Min(p => p.X));
                var b = Math.Min(opening.ClearWidthM, local.Max(p => p.X));
                if (b > a) blocked.Add((a, b));
            }
            foreach (var gap in openings.Where(o => o.HostWallId == wall.Id && o.SillHeightM <= Epsilon && o.ClearHeightM >= 1.8).OrderBy(o => o.OffsetM))
            {
                Block(cursor, gap.OffsetM);
                cursor = Math.Max(cursor, gap.OffsetM + gap.ClearWidthM);
            }
            Block(cursor, length);
        }
        double position = 0;
        var gaps = new List<(double Start, double End)>();
        foreach (var segment in blocked.OrderBy(s => s.Start))
        {
            if (segment.Start > position) gaps.Add((position, segment.Start));
            position = Math.Max(position, segment.End);
        }
        if (position < opening.ClearWidthM) gaps.Add((position, opening.ClearWidthM));
        return gaps;
    }
    private static Point2[] Clip(Point2[] points, double limit, int sign)
    {
        var output = new List<Point2>();
        foreach (var (a, b) in Edges(points))
        {
            var insideA = sign * a.Y <= limit;
            var insideB = sign * b.Y <= limit;
            if (insideA) output.Add(a);
            if (insideA != insideB) output.Add(a + (b - a) * ((sign * limit - a.Y) / (b.Y - a.Y)));
        }
        return output.ToArray();
    }

    public static Point2[] WallFootprint(WallSegment w)
    {
        var along = (w.End - w.Start) * (w.ThicknessM / (2 * w.Start.Distance(w.End)));
        var n = new Point2(-along.Y, along.X);
        return [w.Start + n, w.End + n, w.End - n, w.Start - n];
    }
    private static bool Clashes(WallSegment a, WallSegment b)
    {
        if (OverlapArea(WallFootprint(a), WallFootprint(b)) <= Epsilon) return false;
        // Non-parallel end junctions form normal corner and T connections.
        return Math.Abs(Cross(a.End - a.Start, b.End - b.Start)) <= Epsilon ||
            new[]{MinDistance(a.Start,b.Start,b.End),MinDistance(a.End,b.Start,b.End),
                MinDistance(b.Start,a.Start,a.End),MinDistance(b.End,a.Start,a.End)}.Min() > Epsilon;
    }
}
