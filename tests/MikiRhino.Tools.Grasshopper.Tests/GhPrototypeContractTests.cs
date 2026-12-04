using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhPrototypeContractTests
{
    private static GhGraphRecipe Recipe(bool core = true) => new("1.0", "Twisted Tower", "fixture",
        [
            new("input_floor_count", "NumberSlider", "01_inputs", "floor_count", new(6, 60, 10, 0)),
            new("input_floor_height_m", "NumberSlider", "01_inputs", "floor_height_m", new(2.5, 5, 3.5)),
            new("input_tolerance_m", "NumberSlider", "01_inputs", "tolerance_m", new(.000001, .01, .001, 6)),
            new("input_include_core_podium_crown", "BooleanToggle", "01_inputs", "include_core_podium_crown", ToggleValue: core)
        ], [], Contracts:
        [
            new("floor-count", "floor-count", "slabs_output"),
            new("closed-solids", "solid-breps", "envelope_output"),
            new("height", "height", "envelope_output"),
            new("clearance", "core-clearance", "core_output", "envelope_output", 2)
        ]);

    private static GhBakeObservation[] Valid() =>
        [new("slabs_output", 10, true, true, 32), new("envelope_output", 1, true, false, 35), new("core_output", 1, true, true, 35)];

    [Fact]
    public void AllChecksUseObservedCountsHeightClosureAndClearance()
    {
        var checks = GhPrototypeContracts.Evaluate(Recipe(), Valid(), .001, 2.2);
        Assert.Equal(4, checks.Count);
        Assert.All(checks, check => Assert.Equal("PASS", check.Status));
        Assert.Equal(10, checks.Single(c => c.Id == "floor-count").Actual);
        Assert.Equal(35d, checks.Single(c => c.Id == "height").Actual);
        Assert.Equal(2.2, checks.Single(c => c.Id == "clearance").Actual);
    }

    [Fact]
    public void FailingGeometryProducesActionableChecksWithoutInventedObservations()
    {
        var observed = Valid();
        observed[0] = observed[0] with { Count = 9, ClosedSolids = false };
        observed[1] = observed[1] with { HeightM = 34 };
        var checks = GhPrototypeContracts.Evaluate(Recipe(), observed, .001, null, "zh-CN");
        Assert.All(checks, check => { Assert.Equal("FAIL", check.Status); Assert.False(string.IsNullOrWhiteSpace(check.FixHint)); });
        Assert.Null(checks.Single(c => c.Id == "clearance").Actual);
    }

    [Fact]
    public void DisabledCoreAndPartialBakesDoNotInventClearancePasses()
    {
        Assert.DoesNotContain(GhPrototypeContracts.Evaluate(Recipe(false), Valid()[..2], .001, null), c => c.Id == "clearance");
        var partial = GhPrototypeContracts.Evaluate(Recipe(), [Valid()[0]], .001, null);
        Assert.DoesNotContain(partial, c => c.Id is "clearance" or "height");
    }
}
