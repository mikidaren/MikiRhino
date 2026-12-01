using System.Globalization;
using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;
using MikiRhino.Tools.Options.Models;

namespace MikiRhino.Plugin.Host;

internal static class GoalSeekOptionSet
{
    internal static DesignOptionSet? Create(GoalSeekResult result, string runtime, string locale)
    {
        var rows = new List<GoalSeekCandidate>();
        foreach (var candidate in result.Candidates.Where(c => c.IsCompliant))
        {
            var values = candidate.ParameterValues;
            if (!rows.Any(row => row.ParameterValues.Count == values.Count && values.All(p =>
                row.ParameterValues.TryGetValue(p.Key, out var other) && other == p.Value))) rows.Add(candidate);
        }
        if (rows.Count is < 2 or > 4) return null;
        var options = rows.Select((c, index) =>
        {
            var code = ((char)('A' + index)).ToString();
            return new DesignOption(Guid.NewGuid().ToString("N"), code, AnalysisI18n.Text("analysis.option", locale, code),
                AnalysisI18n.Text("analysis.compliant", locale), null, CardMetrics(c.Metrics),
                DesignOptionSourceKind.GrasshopperParameters, runtime, c.ParameterValues);
        }).ToArray();
        return new(Guid.NewGuid().ToString("N"), AnalysisI18n.Text("analysis.options", locale), null, false, options);
    }

    private static DesignOptionMetrics CardMetrics(IReadOnlyDictionary<string, double> measured)
    {
        double? gfa = null, wwr = null, far = null;
        var custom = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in measured)
        {
            switch (key.Replace("_", "").ToLowerInvariant())
            {
                case "gfam2" when value >= 0: gfa = value; break;
                case "wwrpct" when value is >= 0 and <= 100: wwr = value; break;
                case "far" when value >= 0: far = value; break;
                default: custom.Add(key, value.ToString("G12", CultureInfo.InvariantCulture)); break;
            }
        }
        return new(gfa, wwr, far, CustomMetrics: custom);
    }
}
