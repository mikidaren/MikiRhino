using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

public static class OsmSiteParser
{
    public const double MaximumFeatureDistanceM = 5000;
    private sealed record Way(string Id, Dictionary<string, string> Tags, SiteLatLon[] Points);
    private sealed record Member(string Ref, string Role, SiteLatLon[]? Points);
    private sealed record Relation(string Id, Dictionary<string, string> Tags, Member[] Members);
    private sealed record Feature(string Id, Dictionary<string, string> Tags, SiteLatLon[][] Outer, SiteLatLon[][] Inner, bool Line = false);

    // Only known per-feature data/geometry errors are recoverable. Capacity errors,
    // corrupt top-level documents, duplicate identifiers and unexpected implementation
    // failures still abort the import. Reasons never include untrusted source text.
    private sealed class SkippedFeatures
    {
        private readonly List<string> _reasons = [];
        private string? _firstKey;
        internal int Count { get; private set; }
        internal IReadOnlyList<string> Reasons => _reasons.AsReadOnly();

        private void Record(string kind, string key)
        {
            Count++;
            _firstKey ??= key;
            if (_reasons.Count < 20) _reasons.Add(kind + ": " + key);
        }

        internal bool Try(string kind, Action read, bool parsing = false)
        {
            try { read(); return true; }
            catch (InvalidOperationException error) when (error.Data["i18nKey"] is
                "site.invalidData" or "site.invalidCoordinate" or "site.invalidPolygon" or "site.unsupportedGeometry" or "site.outsideExtent")
            {
                Record(kind, (string)error.Data["i18nKey"]!);
                return false;
            }
            catch (Exception error) when (parsing && (error is KeyNotFoundException or FormatException or ArgumentException or OverflowException ||
                error is InvalidOperationException && !error.Data.Contains("i18nKey")))
            {
                Record(kind, "site.invalidData");
                return false;
            }
        }

        internal InvalidOperationException Empty(string fallback) => SiteI18n.Error(_firstKey ?? fallback);
    }

    public static SiteContextModel ParseOverpassJson(string json, SiteOrigin? origin = null) => ParseJson(json, root =>
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("elements", out var elements) || elements.ValueKind != JsonValueKind.Array ||
            root.TryGetProperty("remark", out _)) throw SiteI18n.Error("site.invalidData");
        var nodes = new Dictionary<string, SiteLatLon>(StringComparer.Ordinal);
        var ways = new Dictionary<string, Way>(StringComparer.Ordinal);
        var relations = new List<Relation>();
        var values = elements.EnumerateArray().ToArray();
        if (values.Length > 100000) throw SiteI18n.Error("site.tooLarge");
        var skipped = new SkippedFeatures();
        var wayIds = new HashSet<string>(StringComparer.Ordinal);
        var relationIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var element in values.Where(element => String(element, "type") == "node"))
            if (!nodes.TryAdd(Id(element.GetProperty("id")), Coordinate(element))) throw SiteI18n.Error("site.invalidData");
        foreach (var element in values.Where(element => String(element, "type") == "way"))
        {
            var id = Id(element.GetProperty("id"));
            if (!wayIds.Add(id)) throw SiteI18n.Error("site.invalidData");
            skipped.Try("way", () =>
            {
                var points = element.TryGetProperty("geometry", out var geometry) ? Geometry(geometry) :
                    element.TryGetProperty("nodes", out var refs) ? refs.EnumerateArray().Select(value => nodes.TryGetValue(Id(value), out var point) ? point : throw SiteI18n.Error("site.invalidData")).ToArray() : [];
                ways.Add(id, new(id, Tags(element), points));
            }, parsing: true);
        }
        foreach (var element in values.Where(element => String(element, "type") == "relation"))
        {
            var id = Id(element.GetProperty("id"));
            if (!relationIds.Add(id)) throw SiteI18n.Error("site.invalidData");
            skipped.Try("relation", () =>
            {
                var tags = Tags(element);
                if (Kind(tags) == 0) return;
                var members = element.GetProperty("members").EnumerateArray().Select(member =>
                {
                    if (String(member, "type") != "way") throw SiteI18n.Error("site.unsupportedGeometry");
                    return new Member(Id(member.GetProperty("ref")), String(member, "role"),
                        member.TryGetProperty("geometry", out var geometry) ? Geometry(geometry) : null);
                }).ToArray();
                relations.Add(new(id, tags, members));
            }, parsing: true);
        }
        return Build(Features(ways, relations, skipped), origin, skipped);
    });

    public static SiteContextModel ParseOsmXml(string xml, SiteOrigin? origin = null)
    {
        CheckSize(xml);
        try
        {
            using var input = new StringReader(xml);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = OverpassQueryBuilder.MaxPayloadBytes });
            var document = XDocument.Load(reader, LoadOptions.None);
            var root = document.Root;
            if (root?.Name != "osm") throw SiteI18n.Error("site.invalidData");
            if (root.Elements().Count() > 100000) throw SiteI18n.Error("site.tooLarge");
            var skipped = new SkippedFeatures();
            var nodes = root.Elements("node").ToDictionary(node => Attribute(node, "id"), node =>
                Coordinate(Number(Attribute(node, "lat")), Number(Attribute(node, "lon"))), StringComparer.Ordinal);
            var ways = new Dictionary<string, Way>(StringComparer.Ordinal);
            var wayIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var way in root.Elements("way"))
            {
                var id = Attribute(way, "id");
                if (!wayIds.Add(id)) throw SiteI18n.Error("site.invalidData");
                skipped.Try("way", () => ways.Add(id, new Way(id, Tags(way),
                    way.Elements("nd").Select(node => nodes.TryGetValue(Attribute(node, "ref"), out var point)
                        ? point : throw SiteI18n.Error("site.invalidData")).ToArray())), parsing: true);
            }
            var relations = new List<Relation>();
            var relationIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var relation in root.Elements("relation"))
            {
                var id = Attribute(relation, "id");
                if (!relationIds.Add(id)) throw SiteI18n.Error("site.invalidData");
                skipped.Try("relation", () =>
                {
                    var tags = Tags(relation);
                    if (Kind(tags) == 0) return;
                    relations.Add(new(id, tags, relation.Elements("member").Select(member =>
                        Attribute(member, "type") != "way" ? throw SiteI18n.Error("site.unsupportedGeometry") :
                        new Member(Attribute(member, "ref"), Attribute(member, "role"), null)).ToArray()));
                }, parsing: true);
            }
            return Build(Features(ways, relations, skipped), origin, skipped);
        }
        catch (Exception error) when (error is XmlException or ArgumentException or FormatException or OverflowException)
        { throw SiteI18n.Error("site.invalidData"); }
    }

    public static SiteContextModel ParseGeoJson(string json, SiteOrigin? origin = null) => ParseJson(json, root =>
    {
        if (root.TryGetProperty("crs", out _)) throw SiteI18n.Error("site.unsupportedGeometry");
        var type = String(root, "type");
        var features = type == "FeatureCollection" ? root.GetProperty("features").EnumerateArray().ToArray() : type == "Feature" ? [root] : throw SiteI18n.Error("site.invalidData");
        if (features.Length > 100000) throw SiteI18n.Error("site.tooLarge");
        var skipped = new SkippedFeatures();
        var result = new List<Feature>();
        var index = 0;
        foreach (var feature in features)
        {
            var before = result.Count;
            if (!skipped.Try("feature", () =>
            {
                if (String(feature, "type") != "Feature") throw SiteI18n.Error("site.invalidData");
                var tags = Tags(feature, "properties");
                var kind = Kind(tags);
                if (kind == 0) return;
                var geometry = feature.GetProperty("geometry");
                var geometryType = String(geometry, "type");
                var coordinates = geometry.GetProperty("coordinates");
                var id = feature.TryGetProperty("id", out var identifier) ? Id(identifier) : $"feature-{++index}";
                SiteLatLon[] Ring(JsonElement value) => value.EnumerateArray().Select(point =>
                {
                    var numbers = point.EnumerateArray().ToArray();
                    if (numbers.Length is < 2 or > 3 || numbers.Any(n => !n.TryGetDouble(out var v) || !double.IsFinite(v))) throw SiteI18n.Error("site.invalidData");
                    return Coordinate(numbers[1].GetDouble(), numbers[0].GetDouble());
                }).ToArray();
                void Polygon(JsonElement value, string polygonId)
                {
                    var rings = value.EnumerateArray().Select(Ring).ToArray();
                    if (rings.Length == 0) throw SiteI18n.Error("site.invalidPolygon");
                    result.Add(new(polygonId, tags, [rings[0]], rings.Skip(1).ToArray()));
                }
                if (geometryType == "Polygon" && kind != 2) Polygon(coordinates, id);
                else if (geometryType == "MultiPolygon" && kind != 2)
                {
                    var polygons = coordinates.EnumerateArray().Select(polygon => polygon.EnumerateArray().Select(Ring).ToArray()).ToArray();
                    if (polygons.Length == 0 || polygons.Any(polygon => polygon.Length == 0)) throw SiteI18n.Error("site.invalidPolygon");
                    result.Add(new(id, tags, polygons.Select(polygon => polygon[0]).ToArray(), polygons.SelectMany(polygon => polygon.Skip(1)).ToArray()));
                }
                else if (geometryType == "LineString" && kind == 2) result.Add(new(id, tags, [Ring(coordinates)], [], true));
                else if (geometryType == "MultiLineString" && kind == 2)
                    result.Add(new(id, tags, coordinates.EnumerateArray().Select(Ring).ToArray(), [], true));
                else throw SiteI18n.Error("site.unsupportedGeometry");
            }, parsing: true)) result.RemoveRange(before, result.Count - before);
        }
        return Build(result, origin, skipped);
    });

    public static async Task<SiteContextModel> ParseFileAsync(string localFilePath, SiteOrigin? origin = null, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!Path.IsPathFullyQualified(localFilePath) ||
                localFilePath.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal) ||
                localFilePath.Split('/', '\\').Contains("..", StringComparer.Ordinal))
                throw SiteI18n.Error("site.fileUnavailable");
            for (FileSystemInfo? entry = new FileInfo(localFilePath); entry is not null;
                 entry = entry is FileInfo file ? file.Directory : ((DirectoryInfo)entry).Parent)
                if (entry.LinkTarget is not null || (entry.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw SiteI18n.Error("site.fileUnavailable");
            var extension = Path.GetExtension(localFilePath).ToLowerInvariant();
            if (extension is not (".osm" or ".geojson" or ".json")) throw SiteI18n.Error("site.fileUnavailable");
            await using var stream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);
            if (stream.Length > OverpassQueryBuilder.MaxPayloadBytes) throw SiteI18n.Error("site.tooLarge");
            var content = await ReadBoundedAsync(stream, cancellationToken).ConfigureAwait(false);
            return extension == ".osm" ? ParseOsmXml(content, origin) : extension == ".geojson" ? ParseGeoJson(content, origin) : ParseOverpassJson(content, origin);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { throw SiteI18n.Error("site.fileUnavailable"); }
    }

    internal static async Task<string> ReadBoundedAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var bytes = new byte[81920];
        int count;
        while ((count = await stream.ReadAsync(bytes, cancellationToken).ConfigureAwait(false)) != 0)
        {
            if (buffer.Length + count > OverpassQueryBuilder.MaxPayloadBytes) throw SiteI18n.Error("site.tooLarge");
            buffer.Write(bytes, 0, count);
        }
        try { return new UTF8Encoding(false, true).GetString(buffer.GetBuffer(), 0, (int)buffer.Length).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw SiteI18n.Error("site.invalidData"); }
    }

    private static IEnumerable<Feature> Features(Dictionary<string, Way> ways, IEnumerable<Relation> relations, SkippedFeatures skipped)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Feature>();
        foreach (var relation in relations)
        {
            skipped.Try("relation", () =>
            {
                if (relation.Tags.GetValueOrDefault("type") != "multipolygon" || relation.Members.Length == 0 ||
                    relation.Tags.ContainsKey("highway"))
                    throw SiteI18n.Error("site.unsupportedGeometry");
                SiteLatLon[][] Rings(string role) => Join(relation.Members.Where(member => member.Role == role || role == "outer" && member.Role == "")
                    .Select(member => member.Points ?? (ways.TryGetValue(member.Ref, out var way) ? way.Points : throw SiteI18n.Error("site.invalidData"))).ToArray());
                if (relation.Members.Any(member => member.Role is not ("" or "outer" or "inner"))) throw SiteI18n.Error("site.unsupportedGeometry");
                result.Add(new($"relation/{relation.Id}", relation.Tags, Rings("outer"), Rings("inner")));
                foreach (var member in relation.Members) used.Add(member.Ref);
            });
        }
        foreach (var way in ways.Values.Where(way => !used.Contains(way.Id) && Kind(way.Tags) != 0))
            result.Add(new($"way/{way.Id}", way.Tags, [way.Points], [], Kind(way.Tags) == 2));
        return result;
    }

    private static SiteLatLon[][] Join(SiteLatLon[][] fragments)
    {
        var pending = fragments.Select(fragment => fragment.ToList()).ToList();
        if (pending.Any(fragment => fragment.Count < 2)) throw SiteI18n.Error("site.invalidData");
        var rings = new List<SiteLatLon[]>();
        while (pending.Count != 0)
        {
            var ring = pending[0];
            pending.RemoveAt(0);
            while (ring[0] != ring[^1])
            {
                var matches = pending.Where(fragment => fragment[0] == ring[^1] || fragment[^1] == ring[^1]).ToArray();
                if (matches.Length != 1) throw SiteI18n.Error("site.invalidPolygon");
                var next = matches[0];
                pending.Remove(next);
                if (next[0] != ring[^1]) next.Reverse();
                ring.AddRange(next.Skip(1));
                if (ring.Count > 2049) throw SiteI18n.Error("site.tooLarge");
            }
            rings.Add(ring.ToArray());
        }
        return rings.ToArray();
    }

    private static SiteContextModel Build(IEnumerable<Feature> source, SiteOrigin? origin, SkippedFeatures skipped)
    {
        var features = source.ToArray();
        var points = features.SelectMany(feature => feature.Outer.Concat(feature.Inner)).SelectMany(ring => ring).ToArray();
        if (features.Length > 5000 || points.Length > 50000) throw SiteI18n.Error("site.tooLarge");
        if (origin is null)
        {
            if (points.Length == 0) throw skipped.Empty("site.invalidOrigin");
            var x = points.Average(point => Math.Cos(point.Latitude * Math.PI / 180) * Math.Cos(point.Longitude * Math.PI / 180));
            var y = points.Average(point => Math.Cos(point.Latitude * Math.PI / 180) * Math.Sin(point.Longitude * Math.PI / 180));
            var z = points.Average(point => Math.Sin(point.Latitude * Math.PI / 180));
            origin = new(Math.Atan2(z, Math.Sqrt(x * x + y * y)) * 180 / Math.PI, Math.Atan2(y, x) * 180 / Math.PI, 2500);
        }
        var projection = new LocalMetricProjection(origin);
        SitePoint2D Project(SiteLatLon point)
        {
            var value = projection.Forward(point.Latitude, point.Longitude);
            if (value.X * value.X + value.Y * value.Y > MaximumFeatureDistanceM * MaximumFeatureDistanceM) throw SiteI18n.Error("site.outsideExtent");
            return value;
        }
        var buildings = new List<SiteBuilding>();
        var roads = new List<SiteRoad>();
        var water = new List<SitePolygon>();
        var parks = new List<SitePolygon>();
        foreach (var feature in features)
        {
            var (buildingStart, roadStart, waterStart, parkStart) = (buildings.Count, roads.Count, water.Count, parks.Count);
            var kindName = feature.Id.StartsWith("relation/", StringComparison.Ordinal) ? "relation" :
                feature.Id.StartsWith("way/", StringComparison.Ordinal) ? "way" : "feature";
            if (!skipped.Try(kindName, () =>
            {
                var kind = Kind(feature.Tags);
                if (feature.Tags.TryGetValue("highway", out var highway) &&
                    (highway == "area" || feature.Tags.GetValueOrDefault("area") == "yes"))
                    throw SiteI18n.Error("site.unsupportedGeometry");
                if (feature.Line)
                {
                    if (feature.Outer.Length == 0) throw SiteI18n.Error("site.invalidData");
                    foreach (var part in feature.Outer)
                    {
                        var line = part.Select(Project).ToArray();
                        if (line.Length < 2 || line.Zip(line.Skip(1)).Any(pair => SiteGeometry.Same(pair.First, pair.Second))) throw SiteI18n.Error("site.invalidData");
                        roads.Add(new(line, feature.Tags["highway"], LengthTag(feature.Tags, "width") ?? 6, feature.Tags.GetValueOrDefault("name")));
                    }
                    return;
                }
                var outers = feature.Outer.Select(ring => SiteGeometry.Ring(ring.Select(Project).ToArray())).ToArray();
                var holes = feature.Inner.Select(ring => SiteGeometry.Ring(ring.Select(Project).ToArray())).ToArray();
                SiteGeometry.ValidateOuterParts(outers);
                if (outers.Length == 0 || holes.Any(hole => outers.Count(outer => SiteGeometry.Contains(outer, hole[0])) != 1)) throw SiteI18n.Error("site.invalidPolygon");
                for (var i = 0; i < outers.Length; i++)
                {
                    var polygon = new SitePolygon(outers[i]) { HolesM = holes.Where(hole => SiteGeometry.Contains(outers[i], hole[0])).ToArray() };
                    SiteGeometry.ValidateHoles(polygon);
                    if (kind == 1)
                    {
                        var height = LengthTag(feature.Tags, "height");
                        var levels = feature.Tags.TryGetValue("building:levels", out var text) ? Number(text) : (double?)null;
                        if (levels is <= 0 or > 250) throw SiteI18n.Error("site.invalidData");
                        buildings.Add(new(outers.Length == 1 ? feature.Id : $"{feature.Id}#{i + 1}", polygon.OuterRingM,
                            height ?? levels * 3.2 ?? 9.6, levels, feature.Tags.GetValueOrDefault("name"),
                            feature.Tags.GetValueOrDefault("building:use") ?? feature.Tags.GetValueOrDefault("building"), height is null && levels is null) { HolesM = polygon.HolesM });
                    }
                    else if (kind == 3) water.Add(polygon);
                    else if (kind == 4) parks.Add(polygon);
                }
            }))
            {
                // A rejected multipart feature must not contribute any partial geometry.
                buildings.RemoveRange(buildingStart, buildings.Count - buildingStart);
                roads.RemoveRange(roadStart, roads.Count - roadStart);
                water.RemoveRange(waterStart, water.Count - waterStart);
                parks.RemoveRange(parkStart, parks.Count - parkStart);
            }
        }
        if (buildings.Count + roads.Count + water.Count + parks.Count == 0)
            throw skipped.Empty("site.invalidData");
        return new(origin, buildings, roads, water, parks) { SkippedCount = skipped.Count, SkippedReasons = skipped.Reasons };
    }

    private static int Kind(IReadOnlyDictionary<string, string> tags) => tags.TryGetValue("building", out var building) && building != "no" ? 1 :
        tags.ContainsKey("highway") ? 2 : tags.GetValueOrDefault("natural") == "water" || tags.GetValueOrDefault("waterway") == "riverbank" ? 3 :
        tags.GetValueOrDefault("leisure") is "park" or "garden" || tags.GetValueOrDefault("landuse") is "forest" or "grass" or "meadow" or "recreation_ground" ? 4 : 0;

    private static double? LengthTag(IReadOnlyDictionary<string, string> tags, string key)
    {
        if (!tags.TryGetValue(key, out var text)) return null;
        var value = text.Trim().ToLowerInvariant();
        var factor = value.EndsWith("ft", StringComparison.Ordinal) || value.EndsWith('\'') ? 0.3048 : 1;
        foreach (var suffix in new[] { "metres", "meters", "metre", "meter", "ft", "m", "'" })
            if (value.EndsWith(suffix, StringComparison.Ordinal)) { value = value[..^suffix.Length].TrimEnd(); break; }
        var number = Number(value) * factor;
        if (number <= 0 || number > 1000) throw SiteI18n.Error("site.invalidData");
        return number;
    }

    private static T ParseJson<T>(string json, Func<JsonElement, T> parse)
    {
        CheckSize(json);
        try { using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 }); return parse(document.RootElement); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or FormatException or ArgumentException or OverflowException ||
                                       error is InvalidOperationException && !error.Data.Contains("i18nKey"))
        { throw SiteI18n.Error("site.invalidData"); }
    }
    private static void CheckSize(string value) { if (Encoding.UTF8.GetByteCount(value) > OverpassQueryBuilder.MaxPayloadBytes) throw SiteI18n.Error("site.tooLarge"); }
    private static double Number(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : throw SiteI18n.Error("site.invalidData");
    private static string String(JsonElement value, string key) => value.GetProperty(key).GetString() ?? throw SiteI18n.Error("site.invalidData");
    private static string Id(JsonElement value) => value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : throw SiteI18n.Error("site.invalidData");
    private static SiteLatLon Coordinate(JsonElement value) => Coordinate(value.GetProperty("lat").GetDouble(), value.GetProperty("lon").GetDouble());
    private static SiteLatLon Coordinate(double lat, double lon) { SiteOrigin.ValidateCoordinate(lat, lon); return new(lat, lon); }
    private static SiteLatLon[] Geometry(JsonElement geometry) => geometry.EnumerateArray().Select(Coordinate).ToArray();
    private static string Attribute(XElement element, string name) => (string?)element.Attribute(name) ?? throw SiteI18n.Error("site.invalidData");
    private static Dictionary<string, string> Tags(XElement element) => element.Elements("tag").ToDictionary(tag => Attribute(tag, "k"), tag => Attribute(tag, "v"), StringComparer.Ordinal);
    private static Dictionary<string, string> Tags(JsonElement value, string name = "tags")
    {
        if (!value.TryGetProperty(name, out var properties) || properties.ValueKind == JsonValueKind.Null) return new(StringComparer.Ordinal);
        return properties.EnumerateObject().Where(property => property.Value.ValueKind != JsonValueKind.Null).ToDictionary(property => property.Name,
            property => property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False ? property.Value.ToString() : throw SiteI18n.Error("site.invalidData"), StringComparer.Ordinal);
    }
}
