namespace MikiRhino.Tools.Site.Localization;

public static class SiteI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["site.invalidOrigin"] = ("Use a finite WGS84 origin and a radius from 10 to 2500 metres.", "请使用有效的 WGS84 原点和 10 至 2500 米的半径。"),
            ["site.invalidCoordinate"] = ("Site coordinates must be finite WGS84 latitude/longitude or valid local metre coordinates.", "场地坐标须为有限的 WGS84 经纬度或有效的局部米制坐标。"),
            ["site.invalidData"] = ("The site file is malformed, incomplete, or has invalid geometry or tags.", "场地文件格式有误、不完整，或包含无效几何和标签。"),
            ["site.invalidPolygon"] = ("Use closed, simple polygon rings with valid, disjoint interior holes.", "请使用闭合且不自交的多边形环，内部孔洞须有效且互不相交。"),
            ["site.unsupportedGeometry"] = ("The site file contains unsupported area geometry. Supply Polygon/MultiPolygon features or complete OSM multipolygon way rings.", "场地文件包含不支持的面几何。请提供 Polygon/MultiPolygon 要素或完整的 OSM 多多边形道路环。"),
            ["site.outsideExtent"] = ("A site feature extends more than 5 km from the origin. Choose a closer origin or a smaller source extract.", "场地要素距离原点超过 5 千米。请选择更近的原点或更小的源数据范围。"),
            ["site.tooLarge"] = ("Site data exceeds the 20 MB payload or supported geometry complexity limit.", "场地数据超过 20 MB 或支持的几何复杂度限制。"),
            ["site.fileUnavailable"] = ("The local site file could not be read. Supply an existing .osm, .geojson, or Overpass .json file.", "无法读取本地场地文件。请提供现有 .osm、.geojson 或 Overpass .json 文件。"),
            ["site.invalidEndpoint"] = ("Use an absolute HTTPS Overpass URL without credentials, query parameters, or a fragment.", "请使用不含凭据、查询参数或片段的绝对 HTTPS Overpass 地址。"),
            ["site.fetchFailed"] = ("The Overpass request failed. Check the endpoint and try a smaller radius.", "Overpass 请求失败。请检查服务地址并尝试更小的半径。"),
            ["site.fetchTimedOut"] = ("The Overpass request timed out. Try a smaller radius or another approved endpoint.", "Overpass 请求超时。请尝试更小的半径或另一个已批准的服务地址。"),
            ["site.redirectRejected"] = ("The Overpass endpoint returned a redirect. Approve and use the destination HTTPS endpoint directly.", "Overpass 服务返回了重定向。请批准并直接使用目标 HTTPS 服务地址。"),
            ["site.invalidSetback"] = ("Setbacks require finite nonnegative metres and a convex site polygon. Front faces south, rear faces north, and east/west-facing edges are sides.", "退界须为有限的非负米数，场地须为凸多边形。南向边为前侧，北向边为后侧，东西向边为侧边。"),
            ["site.fetch.description"] = ("Import approved Overpass or local OSM/GeoJSON site context as native metric buildings, roads (centrelines and width-based planar surfaces by default), water and parks. Remote access follows the active safety mode; manual mode requires approval before the request. Default endpoints may fall back on forbidden responses, rate limits, server errors, transport failures, or timeouts.", "将已批准的 Overpass 或本地 OSM/GeoJSON 场地数据导入为原生米制建筑、道路（默认包含中心线和按宽度生成的平面路面）、水体和公园。远程访问遵循当前安全模式；手动模式须在请求前明确批准。默认端点遇到禁止访问、限流、服务端错误、传输故障或超时时可切换备用端点。"),
            ["site.analyze.description"] = ("Measure current site buildings: clipped footprint-union coverage, estimated FAR and height quantiles; optionally preview convex setbacks. Dominant outward normals define south/front, north/rear, and east/west/side edges.", "测量当前场地建筑：裁剪后基底并集覆盖率、估算容积率和高度分位数；可预览凸多边形退界。外法线主方向定义南/前、北/后和东西/侧边。")
        };

    public static string Text(string key, string locale = "en") => Messages.TryGetValue(key, out var value)
        ? locale == "zh-CN" ? value.Zh : value.En : key;

    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale));
        error.Data["i18nKey"] = key;
        return error;
    }
}
