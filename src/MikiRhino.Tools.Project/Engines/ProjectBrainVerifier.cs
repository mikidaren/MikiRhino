using MikiRhino.Core.Configuration;
using MikiRhino.Tools.Project.Localization;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Engines;

/// <summary>Pure comparison of explicitly supplied or host-measured values. Never infer observations from design intent.</summary>
public static class ProjectBrainVerifier
{
    private static readonly HashSet<string> Standard = new(StringComparer.Ordinal)
        { "max_height_m", "floor_height_m", "floor_count", "max_far", "max_coverage_ratio", "min_clearance_m" };

    internal static bool ValidConstraint(ProjectNumericConstraint rule) =>
        (Standard.Contains(rule.Metric) || rule.Metric == "custom") &&
        rule.Op is "<=" or ">=" or "==" or "<" or ">" && double.IsFinite(rule.Threshold) &&
        (rule.Metric == "custom" || rule.Threshold >= 0);

    internal static bool ValidMetric(string key, double value) =>
        double.IsFinite(value) && (Standard.Contains(key) && value >= 0 &&
            (key != "floor_count" || value == Math.Truncate(value)) ||
            key.StartsWith("custom:", StringComparison.Ordinal) && DesignConstraint.ValidId(key[7..]));

    public static ProjectBrainVerification Evaluate(Guid projectId, int revision,
        IReadOnlyList<ProjectBrainEntry> entries, string[] conflictKeys, IReadOnlyDictionary<string, double> metrics,
        string locale = "en", bool nativeHeight = false)
    {
        if (metrics.Count > 64 || metrics.Any(m => !ValidMetric(m.Key, m.Value)))
            throw new InvalidDataException("project.brainInvalidMetric");
        var checks = new List<ProjectContractCheck>();
        foreach (var row in entries)
        {
            if (row.Kind is not (ProjectKnowledgeKind.UserRequirement or ProjectKnowledgeKind.ConfirmedDecision) ||
                row.Constraint is not { } rule) continue;
            if (!ValidConstraint(rule)) throw new InvalidDataException("project.brainInvalid");
            var metric = rule.Metric == "custom" ? "custom:" + row.Key : rule.Metric;
            var found = metrics.TryGetValue(metric, out var actual);
            var passed = found && (rule.Op switch
            {
                "<=" => actual <= rule.Threshold,
                ">=" => actual >= rule.Threshold,
                "==" => actual == rule.Threshold,
                "<" => actual < rule.Threshold,
                ">" => actual > rule.Threshold,
                _ => false
            });
            var status = !found ? "UNMEASURED" : passed ? "PASS" : "FAIL";
            var hint = !found ? "project.brainMeasure" : passed ? "project.brainPass" :
                rule.Op is "<=" or "<" ? "project.brainReduce" :
                rule.Op is ">=" or ">" ? "project.brainIncrease" : "project.brainMatch";
            checks.Add(new(row.Id, row.Key, status, rule, found ? actual : null,
                ProjectRenderI18n.Text(hint, locale), !found ? "none" :
                    nativeHeight && metric == "max_height_m" ? "native-bounding-box" : "caller-supplied"));
        }
        var overall = conflictKeys.Length > 0 || checks.Any(c => c.Status == "FAIL") ? "FAIL" :
            checks.Any(c => c.Status == "UNMEASURED") ? "UNMEASURED" : checks.Count == 0 ? "NOT_APPLICABLE" : "PASS";
        return new(projectId, revision, overall, overall is "PASS" or "NOT_APPLICABLE", checks.ToArray(), conflictKeys);
    }
}
