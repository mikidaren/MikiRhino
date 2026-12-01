using System.Globalization;
using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Metering;

namespace MikiRhino.Benchmarks;

// This allowlist is the privacy boundary: no session history, arguments, host paths or tool results.
public sealed record CaseScore(string Id, bool Passed, ModelingRunMetrics Metrics);
public sealed record Scorecard(string Mode, IReadOnlyList<CaseScore> Cases);

public static class ScorecardWriter
{
    public static void Write(Scorecard card, string directory)
    {
        Directory.CreateDirectory(directory);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
        File.WriteAllText(Path.Combine(directory, "scorecard.json"), JsonSerializer.Serialize(card, options) + "\n");
        var text = new StringBuilder().AppendLine($"# AEC benchmark · {card.Mode}").AppendLine()
            .AppendLine("Token counts are fixed provider fixtures. Wall time measures this local replay.").AppendLine()
            .AppendLine("| Case | Pass | Input | Output | Cached | Calls without usage | Wall ms | Tool errors | Approvals | Session outcome |")
            .AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---|");
        foreach (var row in card.Cases)
        {
            var m = row.Metrics;
            text.AppendLine(CultureInfo.InvariantCulture, $"| {row.Id} | {(row.Passed ? "PASS" : "FAIL")} | {m.InputTokens} | {m.OutputTokens} | {m.CachedInputTokens} | {m.CallsWithoutUsage} | {m.WallTimeMs} | {m.ToolErrors} | {m.ApprovalChecks} | {m.Outcome} |");
        }
        File.WriteAllText(Path.Combine(directory, "scorecard.md"), text.ToString());
    }
}
