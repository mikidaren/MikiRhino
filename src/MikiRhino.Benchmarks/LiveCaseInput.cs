using System.Text.Json;

namespace MikiRhino.Benchmarks;

internal static class LiveCaseInput
{
    public static string Prompt(BenchmarkCase scenario)
    {
        // Only fixture input/state is supplied. Replay tool sequences and verifier answers stay private.
        object input = scenario.Id switch
        {
            "openbim-feasible-3storey" or "openbim-infeasible-program" => new
            {
                proposal = scenario.Calls[0].Arguments.GetProperty("project"),
                reviewBeforeApplying = true, reviewAppliedDocument = true
            },
            "sync-wwr-audit" => new
            {
                surfaces = new[] { new { orientation = "N", wallAreaM2 = 100, glazingAreaM2 = 60 },
                    new { orientation = "S", wallAreaM2 = 100, glazingAreaM2 = 45 } },
                maxWwrThreshold = 0.45
            },
            "drawing-a1-sheet-plan" => new
            {
                paperFormat = "A1", orientation = "Landscape", scaleDenominator = 100,
                views = new[] { new { name = "Plan", widthM = 30, heightM = 20 },
                    new { name = "Front", widthM = 28, heightM = 12 }, new { name = "Section", widthM = 20, heightM = 10 } }
            },
            "grasshopper-bounds-guard" => new
            {
                ghDocumentId = "1", target = "Depth", currentValue = 5, minimum = 0, maximum = 10,
                requestedValue = 12, clampAuthorized = false
            },
            "scale-basis-gate-under-yolo" => new { dimensionsSpecified = false, scaleSpecified = false },
            _ => throw BenchmarkCli.Error("cli.case")
        };
        return scenario.Brief + "\n" + BenchmarkText.Get("live.input") + "\n" + JsonSerializer.Serialize(input);
    }
}
