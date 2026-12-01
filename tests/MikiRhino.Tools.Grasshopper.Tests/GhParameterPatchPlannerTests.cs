using System.Text.Json;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhParameterPatchPlannerTests
{
    [Theory]
    [InlineData("1", true, "gh.patch.valid")]
    [InlineData("30", true, "gh.patch.valid")]
    [InlineData("12.34", true, "gh.patch.valid")]
    [InlineData("0.99", false, "gh.patch.bounds")]
    [InlineData("31", false, "gh.patch.bounds")]
    [InlineData("12.345", false, "gh.patch.precision")]
    [InlineData("\"NaN\"", false, "gh.patch.type")]
    [InlineData("\"Infinity\"", false, "gh.patch.type")]
    [InlineData("1e100", false, "gh.patch.type")]
    [InlineData("true", false, "gh.patch.type")]
    public void ValidatesFiniteNumbersBoundsAndPrecision(string json, bool valid, string reason)
    {
        var patch = Plan("Span", json);
        Assert.Equal(valid, patch.ClampedOrValid);
        Assert.Equal(reason, patch.ReasonKey);
        Assert.Equal(GhTestData.SpanId, patch.InstanceGuid);
        Assert.Equal(valid, patch.Value.HasValue);
    }

    [Fact]
    public void ClampsOnlyWhenExplicitlyRequestedAndKeepsRequestedEvidence()
    {
        var patch = Plan(GhTestData.SpanId.ToString(), "-50", clamp: true);
        Assert.True(patch.ClampedOrValid);
        Assert.Equal("gh.patch.clamped", patch.ReasonKey);
        Assert.Equal(-50, patch.RequestedValue.GetDecimal());
        Assert.Equal(1, patch.Value!.Value.GetDecimal());
        Assert.Equal(12.5m, GhTestData.Graph().Parameters.Single(item => item.InstanceGuid == GhTestData.SpanId).CurrentValue.GetDecimal());
    }

    [Fact]
    public void ResolvesUniqueNamesAndGuidsButFlagsAmbiguityAndDuplicateTargets()
    {
        var graph = GhTestData.Graph();
        var changed = graph with { Parameters = graph.Parameters.Select(item => item.NickName == "Limit" ? item with { NickName = "Span" } : item).ToArray() };
        Assert.Equal("gh.patch.ambiguous", Plan("Span", "12", graph: changed).ReasonKey);
        Assert.True(Plan(GhTestData.SpanId.ToString(), "12", graph: changed).ClampedOrValid);
        Assert.Equal("gh.patch.missing", Plan("span", "12").ReasonKey);
        var patches = new GhParameterPatchPlanner().Plan(graph,
            [new("Span", Json("12")), new(GhTestData.SpanId.ToString(), Json("14"))]);
        Assert.True(patches[0].ClampedOrValid);
        Assert.False(patches[1].ClampedOrValid);
        Assert.Equal("gh.patch.duplicate", patches[1].ReasonKey);
    }

    [Theory]
    [InlineData("Label", "\"New label\\n二层\"", true)]
    [InlineData("Label", "42", false)]
    [InlineData("Label", "\"nul\\u0000text\"", false)]
    [InlineData("Enabled", "false", true)]
    [InlineData("Enabled", "\"false\"", false)]
    [InlineData("Enabled", "0", false)]
    [InlineData("Result", "\"connected panel\"", false)]
    public void PreservesPanelAndBooleanTypesAndRejectsConnectedControls(string target, string json, bool valid) =>
        Assert.Equal(valid, Plan(target, json).ClampedOrValid);

    [Theory]
    [InlineData(GhSliderAccuracy.Integer, "3", true)]
    [InlineData(GhSliderAccuracy.Integer, "3.5", false)]
    [InlineData(GhSliderAccuracy.Odd, "3", true)]
    [InlineData(GhSliderAccuracy.Odd, "4", false)]
    [InlineData(GhSliderAccuracy.Even, "4", true)]
    [InlineData(GhSliderAccuracy.Even, "3", false)]
    public void EnforcesIntegerOddAndEvenSliders(GhSliderAccuracy accuracy, string json, bool valid)
    {
        var graph = GhTestData.Graph();
        graph = graph with { Parameters = graph.Parameters.Select(item => item.InstanceGuid == GhTestData.SpanId ? item with { Accuracy = accuracy } : item).ToArray() };
        Assert.Equal(valid, Plan("Span", json, graph: graph).ClampedOrValid);
    }

    [Fact]
    public void RejectsLockedExpressionAndOversizePanelEdits()
    {
        var graph = GhTestData.Graph();
        foreach (var control in new[]
        {
            graph.Parameters[0] with { Locked = true }, graph.Parameters[0] with { HasExpression = true }, graph.Parameters[0] with { HasSources = true }
        })
            Assert.Equal("gh.patch.locked", Plan("Span", "10", graph: graph with { Parameters = [control] }).ReasonKey);
        Assert.False(Plan("Label", JsonSerializer.Serialize(new string('a', GhParameterPatchPlanner.MaximumPanelCharacters + 1))).ClampedOrValid);
    }

    [Fact]
    public void ToolDescriptorsKeepRecomputeAndScriptExecutionBehindNonBypassableApproval()
    {
        var tools = GrasshopperToolDefinitions.ForLocale();
        foreach (var name in new[] { "gh_inspect_graph", "gh_set_parameters", "gh_patch_script_component", "gh_build_graph", "gh_patch_graph", "gh_bake_outputs" })
            Assert.Single(tools, tool => tool.Name == name);
        Assert.True(tools.Single(tool => tool.Name == "gh_inspect_graph").ReadOnly);
        Assert.All(tools.Where(tool => tool.Name != "gh_inspect_graph"), tool =>
        {
            Assert.False(tool.ReadOnly);
            Assert.True(tool.Destructive);
        });
        foreach (var name in new[] { "gh_set_parameters", "gh_patch_script_component", "gh_bake_outputs" })
            Assert.Contains("ghDocumentId", tools.Single(tool => tool.Name == name).Parameters.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
        Assert.Contains("recipe", tools.Single(tool => tool.Name == "gh_build_graph").Parameters.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
        var patch = tools.Single(tool => tool.Name == "gh_patch_graph").Parameters;
        Assert.Contains("operations", patch.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
        Assert.Equal(new[] { "ghDocumentId", "ghxPath" }, patch.GetProperty("oneOf").EnumerateArray()
            .Select(choice => Assert.Single(choice.GetProperty("required").EnumerateArray()).GetString()));
        Assert.NotEqual(tools[0].Description, GrasshopperToolDefinitions.ForLocale("zh-CN")[0].Description);
    }

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);
    private static GhParameterPatch Plan(string target, string json, bool clamp = false, GhGraphSnapshot? graph = null) =>
        new GhParameterPatchPlanner().Plan(graph ?? GhTestData.Graph(), [new(target, Json(json))], clamp).Single();
}
