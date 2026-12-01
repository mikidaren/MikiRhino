using System.Globalization;
using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Engines;

public sealed class GoalSeekOptimizer(string locale = "en")
{
    private sealed record Trial(int[] Ticks, GoalSeekCandidate Candidate);

    public GoalSeekResult Optimize(GoalSeekRequest request, IGoalSeekEvaluator evaluator, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Validate(request);
        var domains = request.Parameters;
        var minima = domains.Select(d => DecimalValue(d.Min)).ToArray();
        var steps = domains.Select(d => DecimalValue(d.Step)).ToArray();
        var last = domains.Select((d, i) => (int)decimal.Floor((DecimalValue(d.Max) - minima[i]) / steps[i])).ToArray();
        var trials = new List<Trial>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var random = new Random(request.Seed);
        var budget = request.MaxEvaluations;
        var calls = 0;

        void Evaluate(int[] ticks)
        {
            ct.ThrowIfCancellationRequested();
            if (calls == budget || !visited.Add(string.Join(",", ticks))) return;
            var values = domains.Select((d, i) => (d.Name, Value: (double)(minima[i] + ticks[i] * steps[i])))
                .ToDictionary(row => row.Name, row => row.Value, StringComparer.Ordinal);
            calls++;
            var observed = evaluator.Evaluate(values, ct);
            ct.ThrowIfCancellationRequested();
            var candidate = Score(values, observed, request.Constraints);
            trials.Add(new((int[])ticks.Clone(), candidate));
        }

        var strata = (int)Math.Round(budget * 0.7);
        var columns = domains.Select(_ => Enumerable.Range(0, strata).ToArray()).ToArray();
        foreach (var column in columns) random.Shuffle(column);
        for (var row = 0; row < strata; row++)
            Evaluate(columns.Select((column, i) => (int)((column[row] + random.NextDouble()) / strata * (last[i] + 1))).ToArray());

        IEnumerable<Trial> Ranked() => trials.OrderBy(t => !t.Candidate.IsCompliant)
            .ThenBy(t => t.Candidate.PenaltyScore ?? double.PositiveInfinity)
            .ThenBy(t => t.Candidate.TargetScore ?? double.PositiveInfinity);

        // Re-rank between sweeps so improvements can become the next local centre.
        while (trials.Count < budget)
        {
            var count = trials.Count;
            foreach (var seed in Ranked().ToArray())
            {
                for (var i = 0; i < last.Length && trials.Count < budget; i++)
                {
                    foreach (var delta in new[] { -1, 1 })
                    {
                        var next = (int[])seed.Ticks.Clone();
                        next[i] += delta;
                        if (next[i] >= 0 && next[i] <= last[i]) Evaluate(next);
                    }
                }
                if (trials.Count == budget) break;
            }
            if (trials.Count == count) break; // The connected discrete domain is exhausted.
        }

        var ranked = Ranked().ToArray();
        var pool = ranked.Any(t => t.Candidate.IsCompliant) ? ranked.Where(t => t.Candidate.IsCompliant).ToArray() : ranked;
        var selected = SelectDiverse(pool, domains, request.OptionCount, ct);
        return new(calls, ranked.Count(t => t.Candidate.IsCompliant),
            selected.Select((t, i) => t.Candidate with { OptionCode = ((char)('A' + i)).ToString() }).ToArray());
    }

    private static IReadOnlyList<Trial> SelectDiverse(Trial[] ranked, IReadOnlyList<GoalSeekParameterDomain> domains,
        int count, CancellationToken ct)
    {
        var countToReturn = Math.Min(count, ranked.Length);
        var separated = new bool[ranked.Length, ranked.Length];
        for (var i = 0; i < ranked.Length; i++)
            for (var j = i + 1; j < ranked.Length; j++)
                separated[i, j] = Distance(ranked[i].Ticks, ranked[j].Ticks, domains) >= 0.15;

        // A locally admissible second choice can crowd out both remaining options.
        // Inspect combinations in rank order, trying the best candidate first for every size.
        var indices = new List<int>(countToReturn);
        bool Find(int start, int remaining)
        {
            ct.ThrowIfCancellationRequested();
            if (remaining == 0) return true;
            for (var next = start; next <= ranked.Length - remaining; next++)
            {
                if (!indices.All(previous => separated[previous, next])) continue;
                indices.Add(next);
                if (Find(next + 1, remaining - 1)) return true;
                indices.RemoveAt(indices.Count - 1);
            }
            return false;
        }

        for (var size = countToReturn; size > 0; size--)
            if (Find(0, size)) break;
        // Relax separation only after finding the largest attainable separated subset.
        for (var i = 0; indices.Count < countToReturn; i++)
            if (!indices.Contains(i)) indices.Add(i);
        return indices.Order().Select(i => ranked[i]).ToArray();
    }

    // Round-trip formatting preserves a caller's step lattice beyond the 15 digits of a direct double-to-decimal cast.
    private static decimal DecimalValue(double value) => decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture),
        NumberStyles.Float, CultureInfo.InvariantCulture);

    private static double Distance(int[] a, int[] b, IReadOnlyList<GoalSeekParameterDomain> domains) =>
        Math.Sqrt(domains.Select((d, i) => Math.Pow((a[i] - b[i]) * d.Step / (d.Max - d.Min), 2)).Sum());

    private static GoalSeekCandidate Score(IReadOnlyDictionary<string, double> parameters, IReadOnlyDictionary<string, double> observed,
        IReadOnlyList<GoalSeekConstraint> constraints)
    {
        var metrics = new Dictionary<string, double>(StringComparer.Ordinal);
        double hard = 0, soft = 0;
        var violated = false;
        foreach (var c in constraints)
        {
            if (!observed.TryGetValue(c.MetricName, out var value) || !double.IsFinite(value)) continue;
            metrics.Add(c.MetricName, value);
            // Normalizing each residual by its bound gives comparable penalties across physical units.
            violated |= value < c.MinValue || value > c.MaxValue;
            if (c.MinValue is { } min && value < min) hard += c.Weight * (min - value) / Math.Max(1, Math.Abs(min));
            if (c.MaxValue is { } max && value > max) hard += c.Weight * (value - max) / Math.Max(1, Math.Abs(max));
            if (c.TargetValue is { } target) soft += c.Weight * Math.Abs(value - target) / Math.Max(1, Math.Abs(target));
        }
        var known = metrics.Count == constraints.Count;
        return new("", parameters, metrics, known && !violated, known ? Math.Min(double.MaxValue, hard) : null,
            known ? Math.Min(double.MaxValue, soft) : null);
    }

    public void Validate(GoalSeekRequest r)
    {
        if (!AnalysisSampling.ValidName(r.TargetId) || r.Parameters is not { Count: >= 1 and <= 12 } ||
            r.Constraints is not { Count: >= 1 and <= 16 } || r.OptionCount is < 2 or > 4 || r.MaxEvaluations is < 4 or > 64)
            throw AnalysisI18n.Error("analysis.invalid", locale);
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in r.Parameters)
        {
            if (d is null || !AnalysisSampling.ValidName(d.Name) || !names.Add(d.Name) || !AnalysisSampling.Within(d.Min) ||
                !AnalysisSampling.Within(d.Max) || !(d.Max > d.Min) || d.Step is not (>= 1e-12 and <= 1e12) ||
                (DecimalValue(d.Max) - DecimalValue(d.Min)) / DecimalValue(d.Step) is < 1 or > 1_000_000_000 ||
                (double)DecimalValue(d.Min) != d.Min || (double)DecimalValue(d.Max) != d.Max ||
                d.Step < Math.Max(Math.BitIncrement(d.Min) - d.Min, d.Max - Math.BitDecrement(d.Max)))
                throw AnalysisI18n.Error("analysis.invalid", locale);
        }
        names.Clear();
        foreach (var c in r.Constraints)
            if (c is null || !AnalysisSampling.ValidName(c.MetricName) || !names.Add(c.MetricName) ||
                c.MinValue is null && c.MaxValue is null && c.TargetValue is null || c.MinValue > c.MaxValue ||
                new[] { c.MinValue, c.MaxValue, c.TargetValue }.Any(v => v.HasValue && !AnalysisSampling.Within(v.Value)) ||
                c.Weight is not (> 0 and <= 1e6))
                throw AnalysisI18n.Error("analysis.invalid", locale);
    }
}
