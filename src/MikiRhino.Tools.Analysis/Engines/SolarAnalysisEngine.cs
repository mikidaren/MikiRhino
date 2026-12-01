using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Engines;

public sealed class SolarAnalysisEngine(string locale = "en")
{
    public Task<SolarAnalysisReport> AnalyzeAsync(SolarAnalysisRequest request, IRayOccludeQuery occluder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        AnalysisSampling.Validate(request.SamplePoints, locale);
        if (Math.Abs(request.LatitudeDeg) is not (<= 85) || Math.Abs(request.LongitudeDeg) is not (<= 180) ||
            Math.Abs(request.UtcOffsetHours) is not (<= 14) || request.Year is < 1901 or > 2099 ||
            request.Month is < 1 or > 12 || request.Day < 1 || request.Day > DateTime.DaysInMonth(request.Year, request.Month) ||
            request.StartHour is < 0 or > 23 || request.EndHour < request.StartHour || request.EndHour > 24 ||
            request.StepMinutes is not (15 or 30 or 60) || request.RequiredHours is not (>= 0 and <= 24))
            throw AnalysisI18n.Error("analysis.invalid", locale);
        var spanHours = request.EndHour - request.StartHour;
        var intervals = spanHours * 60 / request.StepMinutes;
        if (intervals > 24) throw AnalysisI18n.Error("analysis.intervals", locale);
        var startUtc = new DateTime(request.Year, request.Month, request.Day, request.StartHour, 0, 0, DateTimeKind.Utc)
            .AddHours(-request.UtcOffsetHours);
        var sun = Enumerable.Range(0, intervals).Select(i => SolarPositionCalculator.ComputeSunPosition(request.LatitudeDeg,
            request.LongitudeDeg, startUtc.AddMinutes((i + 0.5) * request.StepMinutes))).Where(s => s.IsAboveHorizon).ToArray();
        var results = new List<SolarPointResult>(request.SamplePoints.Count);
        foreach (var point in request.SamplePoints)
        {
            ct.ThrowIfCancellationRequested();
            var exposed = 0;
            foreach (var s in sun)
            {
                ct.ThrowIfCancellationRequested();
                if (point.Normal.Dot(s.DirectionEastNorthUp) > 0 && !occluder.IsOccluded(point, s.DirectionEastNorthUp, double.PositiveInfinity))
                    exposed++;
            }
            var hours = exposed * request.StepMinutes / 60d;
            results.Add(new(point.Id, hours, AnalysisSampling.Color(spanHours == 0 ? 0 : hours / spanHours)));
        }
        ct.ThrowIfCancellationRequested();
        var worst = results.MinBy(p => p.Hours)!; var best = results.MaxBy(p => p.Hours)!;
        AnalysisCallout Label(SolarPointResult p, string label) => new(p.Id, request.SamplePoints[results.IndexOf(p)].Position, label);
        return Task.FromResult(new SolarAnalysisReport(worst.Hours, results.Average(p => p.Hours), best.Hours,
            100d * results.Count(p => p.Hours >= request.RequiredHours) / results.Count, results,
            [Label(worst, AnalysisI18n.Text("analysis.lowSun", locale, worst.Hours, Math.Max(0, request.RequiredHours - worst.Hours))),
             Label(best, AnalysisI18n.Text("analysis.highSun", locale, best.Hours))]));
    }
}
