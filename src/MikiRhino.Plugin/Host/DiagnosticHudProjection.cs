using System.Globalization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Localization;
using MikiRhino.OpenBim.Models;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Plugin.Host;

/// <summary>Pure diagnostic projection; native adapters resolve anchors from verified document objects.</summary>
internal static class DiagnosticHudProjection
{
    internal static string Text(string key, string locale, params object?[] values) =>
        string.Format(CultureInfo.InvariantCulture, HostI18n.Text("host.hud." + key, locale), values);

    internal static IReadOnlyList<HudCallout> Wwr(WwrReport report, double threshold, Func<Guid, HudPoint3D?> anchor, string locale)
    {
        var violations = report.ViolatingObjectIds.ToHashSet();
        return report.OrientationBreakdown.Where(row => row.Wwr > threshold)
            .SelectMany(row => row.ObjectIds.Where(violations.Contains).Select(id => new { Id = id, Row = row }))
            .Select(row => anchor(row.Id) is { } point ? new HudCallout(row.Id, point,
                SelectionSummary.CleanLabel(Text("wwr", locale, HostI18n.Text("host.hud." + row.Row.Orientation, locale), row.Row.Wwr, threshold)), HudSeverity.Error) : null)
            .OfType<HudCallout>().Take(PreviewState.MaximumCallouts).ToArray();
    }

    internal static IReadOnlyList<HudCallout> Spatial(SpatialReviewReport report, BuildingProject project,
        Func<string, (Guid Id, HudPoint3D Anchor)?> resolve, string locale)
    {
        var findings = report.AreaFindings.Concat(report.OverlapFindings).Concat(report.OpeningFindings).Concat(report.CirculationFindings)
            .SelectMany(finding => finding.ElementIds.Select(id => (Id: id, Finding: finding)))
            .GroupBy(row => row.Id, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.First().Finding, StringComparer.Ordinal);
        var result = new List<HudCallout>();
        foreach (var id in report.FailingElementIds)
        {
            if (!findings.TryGetValue(id, out var finding) || resolve(id) is not { } target) continue;
            var code = finding.Code;
            var measured = finding.Measured;
            if (code == "opening.impassable" && project.Openings.FirstOrDefault(opening => opening.Id == id) is { } opening)
            {
                (code, measured) = opening.ClearWidthM < 0.60 ? ("opening.width", opening.ClearWidthM) :
                    opening.ClearHeightM < 1.80 ? ("opening.height", opening.ClearHeightM) : ("opening.sill", opening.SillHeightM);
            }
            result.Add(new(target.Id, target.Anchor, SelectionSummary.CleanLabel(id + ": " + Text(code, locale, measured)), HudSeverity.Error));
            if (result.Count == PreviewState.MaximumCallouts) break;
        }
        return result.AsReadOnly();
    }
}
