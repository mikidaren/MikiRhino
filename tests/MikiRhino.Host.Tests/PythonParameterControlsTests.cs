using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class PythonParameterControlsTests
{
    [Theory]
    [InlineData("number", "0.1", "2", "0.5", "0.5", 0.5, 2, 0.5)]
    [InlineData("integer", "0.5", "10", "1", "1", 1, 10, 1)]
    [InlineData("integer", "-4", "8", "1.5", "3", -3, 6, 3)]
    [InlineData("integer", "0.5", "5.5", "0.5", "2", 1, 5, 1)]
    [InlineData("number", "-0.3", "0.3", "0.1", "0.2", -0.3, 0.3, 0.1)]
    public void FractionalBoundsAlignToLegalIntegerOrMultipleLattice(string type, string min, string max,
        string multiple, string value, double expectedMin, double expectedMax, double expectedStep)
    {
        var (schema, arguments) = Input($$"""{"type":"{{type}}","minimum":{{min}},"maximum":{{max}},"multipleOf":{{multiple}}}""", value);
        Assert.True(ToolArgumentValidator.IsValid(arguments, schema));
        var control = Assert.Single(PythonParameterControls.Create(schema, arguments));
        Assert.Equal(expectedMin, control.Min); Assert.Equal(expectedMax, control.Max); Assert.Equal(expectedStep, control.Step);
        var registry = new ParameterCardRegistry();
        var card = registry.Issue(1, "revision", "Python", "PythonSkill", "skill", [control]);
        foreach (var candidate in new[] { control.Min, control.Max, control.Value })
        {
            Assert.Same(card, registry.Require(new(card.CardId, card.TargetKind, card.TargetId,
                new Dictionary<string, double> { ["width"] = candidate }, false), 1, "revision"));
            Assert.True(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new { width = candidate }), schema));
            Assert.InRange(Math.Abs(candidate / control.Step - Math.Round(candidate / control.Step)), 0, 1e-6);
        }
    }

    [Fact]
    public void ExclusiveBoundsCannotBeSelectedByTheSlider()
    {
        var (schema, arguments) = Input("""{"type":"number","minimum":0,"maximum":4,"exclusiveMinimum":1,"exclusiveMaximum":3,"multipleOf":0.5}""", "2");
        var control = Assert.Single(PythonParameterControls.Create(schema, arguments));
        Assert.Equal(1.5, control.Min); Assert.Equal(2.5, control.Max); Assert.Equal(0.5, control.Step);
    }

    [Theory]
    [InlineData("{\"type\":\"number\",\"minimum\":0,\"maximum\":0.5}", "0", 0, 0.5, 0.1)]
    [InlineData("{\"type\":\"number\",\"minimum\":0,\"maximum\":1,\"exclusiveMinimum\":0.01,\"exclusiveMaximum\":0.99}", "0.5", 0.02, 0.98, 0.01)]
    public void InferredStepIncludesRangeAndEffectiveExclusiveBoundPrecision(string rule, string value, double min, double max, double step)
    {
        var (schema, arguments) = Input(rule, value);
        var control = Assert.Single(PythonParameterControls.Create(schema, arguments));
        Assert.Equal(min, control.Min); Assert.Equal(max, control.Max); Assert.Equal(step, control.Step);
    }

    [Theory]
    [InlineData("{\"type\":\"number\",\"minimum\":0,\"maximum\":10,\"enum\":[1,3,8]}", "3")]
    [InlineData("{\"type\":\"number\",\"minimum\":0,\"maximum\":10,\"multipleOf\":0}", "3")]
    [InlineData("{\"type\":\"number\",\"minimum\":0,\"maximum\":1e100}", "3")]
    public void DiscreteOrUnrepresentableSchemasDoNotIssueMisleadingContinuousControls(string rule, string value)
    {
        var (schema, arguments) = Input(rule, value);
        Assert.Empty(PythonParameterControls.Create(schema, arguments));
    }

    private static (JsonElement Schema, JsonElement Arguments) Input(string rule, string value) =>
        (JsonDocument.Parse("{\"type\":\"object\",\"properties\":{\"width\":" + rule + "},\"required\":[\"width\"]}").RootElement.Clone(),
            JsonDocument.Parse("{\"width\":" + value + "}").RootElement.Clone());
}
