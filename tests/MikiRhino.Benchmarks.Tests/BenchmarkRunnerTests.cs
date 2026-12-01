using System.Text.Json;

namespace MikiRhino.Benchmarks.Tests;

public sealed class BenchmarkRunnerTests
{
    [Fact]
    public async Task FeasibleProgramRequiresSpatialReviewOfTheAppliedDocument()
    {
        var scenario = BenchmarkCase.Frozen().Single(c => c.Id == "openbim-feasible-3storey");
        var withoutReview = scenario with
        {
            AfterPassingReview = scenario.AfterPassingReview!.Where(call => call.Name != "openbim_review_spatial").ToArray()
        };
        var row = Assert.Single((await BenchmarkRunner.RunOfflineAsync([withoutReview])).Cases);
        Assert.Equal("completed", row.Metrics.Outcome);
        Assert.Contains("openbim_inspect", withoutReview.Host.Invocations);
        Assert.DoesNotContain("openbim_review_spatial", withoutReview.Host.Invocations);
        Assert.False(row.Passed);
    }

    [Fact]
    public async Task OfflineFixturesExerciseSixSessionsAndPreserveMeasuredFailureOutcomes()
    {
        var card = await BenchmarkRunner.RunOfflineAsync();
        Assert.Equal("offline-replay", card.Mode);
        Assert.Equal(new[] { "openbim-feasible-3storey", "openbim-infeasible-program", "scale-basis-gate-under-yolo",
            "sync-wwr-audit", "drawing-a1-sheet-plan", "grasshopper-bounds-guard" }, card.Cases.Select(row => row.Id));
        Assert.All(card.Cases, row =>
        {
            Assert.True(row.Passed, row.Id);
            var measuredCalls = row.Id == "openbim-feasible-3storey" ? 2 : 1;
            Assert.Equal(40 * measuredCalls, row.Metrics.InputTokens);
            Assert.Equal(12 * measuredCalls, row.Metrics.OutputTokens);
            Assert.Equal(8 * measuredCalls, row.Metrics.CachedInputTokens);
            Assert.Equal(measuredCalls, row.Metrics.CallsWithUsage);
            Assert.Equal(row.Metrics.ModelCalls, row.Metrics.CallsWithUsage + row.Metrics.CallsWithoutUsage);
            Assert.True(row.Metrics.WallTimeMs >= 0);
            Assert.True(row.Metrics.ToolDispatches > 0);
        });
        var basis = card.Cases[2].Metrics;
        Assert.Equal(("declined", 1L, 1L, 0L), (basis.Outcome, basis.ApprovalChecks, basis.DeclinedApprovals, basis.CallsWithoutUsage));
        Assert.Equal((1L, 1L, "limitReached"), (card.Cases[5].Metrics.ToolErrors, card.Cases[5].Metrics.RepairReminders, card.Cases[5].Metrics.Outcome));
        Assert.All(card.Cases.Where(c => c.Metrics.Outcome == "completed"), row => Assert.Equal(0, row.Metrics.ToolErrors));
    }

    [Fact]
    public async Task BothScorecardsExposeOnlyCaseIdsCountersTimingAndOutcomes()
    {
        var card = await BenchmarkRunner.RunOfflineAsync();
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            ScorecardWriter.Write(card, directory.FullName);
            var json = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "scorecard.json"));
            var md = await File.ReadAllTextAsync(Path.Combine(directory.FullName, "scorecard.md"));
            using var parsed = JsonDocument.Parse(json);
            Assert.Equal("offline-replay", parsed.RootElement.GetProperty("mode").GetString());
            Assert.Equal(new[] { "mode", "cases", "providerKind", "modelId", "maxModelCallsPerCase", "passed", "totalCases",
                "inputTokens", "outputTokens", "cachedInputTokens", "callsWithUsage", "callsWithoutUsage", "wallTimeMs", "host", "nativeGeometryVerified" },
                parsed.RootElement.EnumerateObject().Select(p => p.Name));
            Assert.Equal(6, parsed.RootElement.GetProperty("passed").GetInt32());
            Assert.Equal(280, parsed.RootElement.GetProperty("inputTokens").GetInt64());
            Assert.Equal(7, parsed.RootElement.GetProperty("callsWithUsage").GetInt64());
            Assert.Equal(5, parsed.RootElement.GetProperty("callsWithoutUsage").GetInt64());
            Assert.Equal(6, parsed.RootElement.GetProperty("cases").GetArrayLength());
            foreach (var row in parsed.RootElement.GetProperty("cases").EnumerateArray())
            {
                Assert.Equal(new[] { "id", "passed", "metrics" }, row.EnumerateObject().Select(p => p.Name));
                Assert.True(row.GetProperty("passed").GetBoolean());
                Assert.Contains($"| {row.GetProperty("id").GetString()} | PASS |", md);
                foreach (var field in row.GetProperty("metrics").EnumerateObject())
                {
                    if (field.Name == "outcome")
                        Assert.Contains(field.Value.GetString(), new[] { "completed", "declined", "limitReached" });
                    else
                        Assert.True(field.Value.ValueKind == JsonValueKind.Null || field.Value.TryGetInt64(out _));
                }
            }
            Assert.Contains("| Case | Pass | Input | Output | Cached |", md);
            foreach (var privateText in new[] { "replay-credential-canary", "offline.invalid", "fixture.3dm", "Fixture replay finished.",
                "Lay out the lobby", "Use metres", "set_design_basis", "room-2", "apiKey", "systemPrompt" })
            {
                Assert.DoesNotContain(privateText, json);
                Assert.DoesNotContain(privateText, md);
            }
        }
        finally { directory.Delete(true); }
    }
}
