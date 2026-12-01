using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Engines;

public sealed class ViewQualityEngine(string locale = "en")
{
    public Task<ViewQualityReport> AnalyzeAsync(ViewQualityRequest request, IRayOccludeQuery occluder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        AnalysisSampling.Validate(request.SamplePoints, locale);
        var landmarks = request.TargetLandmarks ?? [];
        if (request.RayCount is < 16 or > 64 || landmarks.Count > 32 || landmarks.Any(p => !AnalysisSampling.Valid(p)))
            throw AnalysisI18n.Error("analysis.invalid", locale);
        var directions = Enumerable.Range(0, request.RayCount).Select(i =>
        {
            // Equal-solid-angle Fibonacci hemisphere; cosine weighting below integrates irradiance on a horizontal plane.
            var z = (i + 0.5) / request.RayCount;
            var az = i * Math.PI * (3 - Math.Sqrt(5));
            var radius = Math.Sqrt(1 - z * z);
            var ringAz = i * 2 * Math.PI / request.RayCount;
            return (Sky: new Vector3D(radius * Math.Cos(az), radius * Math.Sin(az), z),
                    Ring: new Vector3D(Math.Cos(ringAz), Math.Sin(ringAz), 0));
        }).ToArray();
        var results = new List<ViewPointResult>(request.SamplePoints.Count);
        foreach (var point in request.SamplePoints)
        {
            double sky = 0; var open = 0; var visible = 0;
            foreach (var (hemisphere, ring) in directions)
            {
                ct.ThrowIfCancellationRequested();
                if (!occluder.IsOccluded(point, hemisphere, double.PositiveInfinity)) sky += 2 * hemisphere.Z;
                if (!occluder.IsOccluded(point, ring, double.PositiveInfinity)) open++;
            }
            foreach (var target in landmarks)
            {
                ct.ThrowIfCancellationRequested();
                var delta = new Vector3D(target.X - point.Position.X, target.Y - point.Position.Y, target.Z - point.Position.Z);
                var distance = delta.Length;
                if (distance == 0) throw AnalysisI18n.Error("analysis.invalid", locale);
                var direction = new Vector3D(delta.X / distance, delta.Y / distance, delta.Z / distance);
                if (!occluder.IsOccluded(point, direction, distance)) visible++;
            }
            var svf = Math.Clamp(sky / request.RayCount, 0, 1);
            results.Add(new(point.Id, svf, 100d * open / request.RayCount,
                landmarks.Count == 0 ? null : 100d * visible / landmarks.Count, AnalysisSampling.Color(svf)));
        }
        ct.ThrowIfCancellationRequested();
        var worst = results.MinBy(p => p.SkyViewFactor)!; var best = results.MaxBy(p => p.SkyViewFactor)!;
        AnalysisCallout Label(ViewPointResult p, string key) => new(p.Id, request.SamplePoints[results.IndexOf(p)].Position,
            AnalysisI18n.Text(key, locale, p.SkyViewFactor));
        return Task.FromResult(new ViewQualityReport(results.Average(p => p.SkyViewFactor), results.Average(p => p.HorizontalOpennessPct),
            results.Average(p => p.LandmarkVisibilityPct), results, [Label(worst, "analysis.lowSky"), Label(best, "analysis.highSky")]));
    }
}
