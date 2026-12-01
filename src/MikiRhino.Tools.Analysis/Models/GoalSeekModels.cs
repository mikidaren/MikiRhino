namespace MikiRhino.Tools.Analysis.Models;

public sealed record GoalSeekParameterDomain(string Name, double Min, double Max, double Step);
public sealed record GoalSeekConstraint(string MetricName, double? MinValue = null, double? MaxValue = null, double? TargetValue = null, double Weight = 1);
public sealed record GoalSeekRequest(string TargetId, IReadOnlyList<GoalSeekParameterDomain> Parameters,
    IReadOnlyList<GoalSeekConstraint> Constraints, int OptionCount = 3, int MaxEvaluations = 32, int Seed = 42, bool PresentOptions = true,
    string? RhinoDocumentSerial = null);
public interface IGoalSeekEvaluator
{
    // Missing metrics are omitted. A failed but safely restored solve returns an empty map.
    IReadOnlyDictionary<string, double> Evaluate(IReadOnlyDictionary<string, double> parameters, CancellationToken cancellationToken);
}
public sealed record GoalSeekCandidate(string OptionCode, IReadOnlyDictionary<string, double> ParameterValues,
    IReadOnlyDictionary<string, double> Metrics, bool IsCompliant, double? PenaltyScore, double? TargetScore);
public sealed record GoalSeekResult(int TotalEvaluations, int FeasibleCount, IReadOnlyList<GoalSeekCandidate> Candidates);
