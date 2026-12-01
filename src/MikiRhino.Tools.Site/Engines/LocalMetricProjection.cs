using MikiRhino.Tools.Site.Localization;
using MikiRhino.Tools.Site.Models;

namespace MikiRhino.Tools.Site.Engines;

/// <summary>
/// Orthographic local tangent chart for WGS84 angular coordinates, using the IUGG mean Earth radius.
/// This is a spherical site-context approximation, not an ellipsoidal survey coordinate system.
/// East/north axes remain defined at the poles by the origin longitude. Dateline differences wrap.
/// </summary>
public sealed class LocalMetricProjection(SiteOrigin origin)
{
    public const double EarthRadiusM = 6371008.8;
    private const double Radians = Math.PI / 180;
    private readonly double _sinLatitude = Math.Sin(origin.Latitude * Radians);
    private readonly double _cosLatitude = Math.Cos(origin.Latitude * Radians);

    public SitePoint2D Forward(double latitude, double longitude)
    {
        SiteOrigin.ValidateCoordinate(latitude, longitude);
        var lat = latitude * Radians;
        var delta = (longitude - origin.Longitude) * Radians;
        var cosLat = Math.Cos(lat);
        // The far hemisphere is ambiguous under the inverse tangent-plane projection.
        if (_sinLatitude * Math.Sin(lat) + _cosLatitude * cosLat * Math.Cos(delta) <= 0)
            throw SiteI18n.Error("site.outsideExtent");
        return new(EarthRadiusM * cosLat * Math.Sin(delta),
            EarthRadiusM * (_cosLatitude * Math.Sin(lat) - _sinLatitude * cosLat * Math.Cos(delta)));
    }

    public SiteLatLon Inverse(SitePoint2D point)
    {
        var x = point.X / EarthRadiusM;
        var y = point.Y / EarthRadiusM;
        var distance2 = x * x + y * y;
        if (!double.IsFinite(distance2) || distance2 >= 1) throw SiteI18n.Error("site.invalidCoordinate");
        var z = Math.Sqrt(1 - distance2);
        var latitude = Math.Asin(Math.Clamp(y * _cosLatitude + z * _sinLatitude, -1, 1)) / Radians;
        var longitude = origin.Longitude + Math.Atan2(x, z * _cosLatitude - y * _sinLatitude) / Radians;
        return new(latitude, ((longitude + 180) % 360 + 360) % 360 - 180);
    }
}
