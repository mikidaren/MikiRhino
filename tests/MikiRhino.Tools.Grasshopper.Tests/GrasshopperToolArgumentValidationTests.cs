using System.Text.Json;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GrasshopperToolArgumentValidationTests
{
    [Theory]
    [InlineData("42.5", true)]
    [InlineData("\"panel text\"", true)]
    [InlineData("true", true)]
    [InlineData("false", true)]
    [InlineData("{}", false)]
    [InlineData("[]", false)]
    [InlineData("null", false)]
    public void ValidatesActualGhParameterToolSchema(string value, bool expected)
    {
        var schema = Assert.Single(GrasshopperToolDefinitions.ForLocale(), tool => tool.Name == "gh_set_parameters").Parameters;
        using var arguments = JsonDocument.Parse("{\"ghDocumentId\":\"1\",\"patches\":[{\"target\":\"control\",\"value\":" + value + "}]}");
        Assert.Equal(expected, ToolArgumentValidator.IsValid(arguments.RootElement, schema));
    }

    [Theory]
    [InlineData("1", "{\"anyOf\":[{\"type\":\"integer\"},{\"type\":\"number\"}]}", true)]
    [InlineData("1", "{\"oneOf\":[{\"type\":\"integer\"},{\"type\":\"number\"}]}", false)]
    [InlineData("1.5", "{\"oneOf\":[{\"type\":\"integer\"},{\"type\":\"number\"}]}", true)]
    [InlineData("1", "{\"type\":\"string\",\"anyOf\":[{\"type\":\"number\"}]}", false)]
    [InlineData("1", "{\"oneOf\":[]}", false)]
    [InlineData("1", "{\"anyOf\":{}}", false)]
    public void CombinatorsPreserveSiblingAndExactMatchSemantics(string value, string schema, bool expected)
    {
        using var argument = JsonDocument.Parse(value);
        using var rule = JsonDocument.Parse(schema);
        Assert.Equal(expected, ToolArgumentValidator.IsValid(argument.RootElement, rule.RootElement));
    }

    [Fact]
    public void CombinationBranchesDoNotBypassDepthLimit()
    {
        var schema = "{\"type\":\"number\"}";
        for (var i = 0; i < 17; i++) schema = "{\"anyOf\":[" + schema + "]}";
        using var argument = JsonDocument.Parse("1");
        using var rule = JsonDocument.Parse(schema, new JsonDocumentOptions { MaxDepth = 64 });
        Assert.False(ToolArgumentValidator.IsValid(argument.RootElement, rule.RootElement));
    }
}
