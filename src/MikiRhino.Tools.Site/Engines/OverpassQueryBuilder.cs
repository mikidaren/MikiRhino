using System.Globalization;
using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

public static class OverpassQueryBuilder
{
    public const string DefaultEndpoint = "https://overpass-api.de/api/interpreter";
    public static IReadOnlyList<string> DefaultEndpoints { get; } = Array.AsReadOnly(new[]
    {
        DefaultEndpoint,
        "https://overpass.kumi.systems/api/interpreter",
        "https://lz4.overpass-api.de/api/interpreter"
    });
    public const int MaxPayloadBytes = 20 * 1024 * 1024;

    public static Uri ValidateEndpoint(string endpointUrl)
    {
        if (!Uri.TryCreate(endpointUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(uri.Host) || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw SiteI18n.Error("site.invalidEndpoint");
        return uri;
    }

    /// <summary>Bounds the requested selection, not entire returned ways. Complete features may extend to the parser's 5 km locality cap.</summary>
    public static string Build(SiteOrigin origin)
    {
        var angular = origin.RadiusM / LocalMetricProjection.EarthRadiusM;
        var latitude = origin.Latitude * Math.PI / 180;
        var south = Math.Max(-90, origin.Latitude - angular * 180 / Math.PI);
        var north = Math.Min(90, origin.Latitude + angular * 180 / Math.PI);
        var delta = Math.Abs(latitude) + angular >= Math.PI / 2 ? 180 :
            Math.Asin(Math.Sin(angular) / Math.Cos(latitude)) * 180 / Math.PI;
        var west = origin.Longitude - delta;
        var east = origin.Longitude + delta;
        (double West, double East)[] ranges = delta == 180 ? [(-180, 180)] : west < -180 ?
            [(-180, east), (west + 360, 180)] : east > 180 ? [(west, 180), (-180, east - 360)] : [(west, east)];
        var clauses = new List<string>();
        foreach (var range in ranges)
        {
            var bbox = string.Join(',', new[] { south, range.West, north, range.East }.Select(value => value.ToString("F8", CultureInfo.InvariantCulture)));
            foreach (var selector in new[] { "way[building][building!=no]", "relation[building][building!=no]", "way[highway]",
                         "way[natural=water]", "relation[natural=water]", "way[waterway=riverbank]", "relation[waterway=riverbank]",
                         "way[leisure~\"^(park|garden)$\"]", "relation[leisure~\"^(park|garden)$\"]", "way[landuse~\"^(forest|grass|meadow|recreation_ground)$\"]", "relation[landuse~\"^(forest|grass|meadow|recreation_ground)$\"]" })
                clauses.Add($"{selector}({bbox});");
        }
        return $"[out:json][timeout:25][maxsize:{MaxPayloadBytes}];({string.Concat(clauses)});out body geom;";
    }
}
