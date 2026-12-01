using System.Globalization;
using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Metering;

namespace MikiRhino.Benchmarks;

// This allowlist is the privacy boundary: no session history, arguments, host paths or tool results.
public sealed record CaseScore(string Id, bool Passed, ModelingRunMetrics Metrics);
public sealed record Scorecard(string Mode, IReadOnlyList<CaseScore> Cases,
    string ProviderKind = "OpenAiCompatible", string ModelId = "offline-fixture", int? MaxModelCallsPerCase = null)
{
    public int Passed => Cases.Count(row => row.Passed);
    public int TotalCases => Cases.Count;
    public long? InputTokens => Sum(Cases.Select(row => row.Metrics.InputTokens));
    public long? OutputTokens => Sum(Cases.Select(row => row.Metrics.OutputTokens));
    public long? CachedInputTokens => Sum(Cases.Select(row => row.Metrics.CachedInputTokens));
    public long CallsWithUsage => Sum(Cases.Select(row => (long?)row.Metrics.CallsWithUsage)) ?? 0;
    public long CallsWithoutUsage => Sum(Cases.Select(row => (long?)row.Metrics.CallsWithoutUsage)) ?? 0;
    public long WallTimeMs => Sum(Cases.Select(row => (long?)row.Metrics.WallTimeMs)) ?? 0;
    public string Host => "deterministic-aec-benchmark";
    public bool NativeGeometryVerified => false;

    private static long? Sum(IEnumerable<long?> values)
    {
        long? total = null;
        foreach (var value in values)
            if (value.HasValue) total = (long)Math.Min(long.MaxValue, (decimal)(total ?? 0) + value.Value);
        return total;
    }
}

public static class ScorecardWriter
{
    public static void Write(Scorecard card, string directory)
    {
        Directory.CreateDirectory(directory);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
        File.WriteAllText(Path.Combine(directory, "scorecard.json"), JsonSerializer.Serialize(card, options) + "\n");
        var text = new StringBuilder().AppendLine(string.Format(CultureInfo.InvariantCulture, BenchmarkText.Get("card.title"), card.Mode)).AppendLine()
            .AppendLine(BenchmarkText.Get(card.Mode == "live-byok" ? "card.live" : "card.offline")).AppendLine()
            .AppendLine(BenchmarkText.Get("card.scope")).AppendLine()
            .AppendLine(string.Format(CultureInfo.InvariantCulture, BenchmarkText.Get("card.summary"),
                card.ProviderKind, card.ModelId, card.Passed, card.TotalCases, card.MaxModelCallsPerCase?.ToString(CultureInfo.InvariantCulture) ?? BenchmarkText.Get("card.replayLimit"))).AppendLine()
            .AppendLine(string.Format(CultureInfo.InvariantCulture, BenchmarkText.Get("card.totals"),
                Count(card.InputTokens), Count(card.OutputTokens), Count(card.CachedInputTokens), card.CallsWithUsage, card.CallsWithoutUsage, card.WallTimeMs)).AppendLine()
            .AppendLine(BenchmarkText.Get("card.columns"))
            .AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|");
        foreach (var row in card.Cases)
        {
            var m = row.Metrics;
            text.AppendLine(CultureInfo.InvariantCulture, $"| {row.Id} | {(row.Passed ? "PASS" : "FAIL")} | {Count(m.InputTokens)} | {Count(m.OutputTokens)} | {Count(m.CachedInputTokens)} | {m.CallsWithUsage} | {m.CallsWithoutUsage} | {m.WallTimeMs} | {m.ToolErrors} | {m.ApprovalChecks} | {m.Outcome} |");
        }
        File.WriteAllText(Path.Combine(directory, "scorecard.md"), text.ToString());
    }

    private static string Count(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? BenchmarkText.Get("card.unknown");
}
