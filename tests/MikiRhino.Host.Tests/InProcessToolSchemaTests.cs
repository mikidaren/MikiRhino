using System.Text.Json;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.Host.Tests;

public sealed class InProcessToolSchemaTests
{
    public static TheoryData<string, bool, bool> Required => new()
    {
        { "get_scene_summary", true, false }, { "list_layers", true, false },
        { "list_objects", true, false }, { "get_selected_objects", true, false },
        { "inspect_geometry", true, false }, { "select_objects", true, false },
        { "highlight_objects", true, false }, { "capture_viewport", true, false },
        { "run_python_script", false, true }
    };

    [Theory, MemberData(nameof(Required))]
    public void EveryRequiredToolHasStrictSchemaAndSafetyAnnotation(string name, bool readOnly, bool destructive)
    {
        var tool = Assert.Single(InProcessToolDefinitions.All, x => x.Name == name);
        Assert.Equal(readOnly, tool.ReadOnly); Assert.Equal(destructive, tool.Destructive);
        Assert.False(string.IsNullOrWhiteSpace(tool.Description));
        var schema = tool.Parameters;
        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        var properties = schema.GetProperty("properties");
        foreach (var required in schema.GetProperty("required").EnumerateArray())
            Assert.True(properties.TryGetProperty(required.GetString()!, out _));
        foreach (var property in properties.EnumerateObject())
            Assert.Equal(JsonValueKind.String, property.Value.GetProperty("type").ValueKind);
    }

    [Fact]
    public void ToolSetIsUniqueAndPythonDemandsExplicitDocumentBinding()
    {
        Assert.Equal(9, InProcessToolDefinitions.All.Count);
        Assert.Equal(9, InProcessToolDefinitions.All.Select(x => x.Name).Distinct().Count());
        var python = Assert.Single(InProcessToolDefinitions.All, x => x.Name == "run_python_script");
        Assert.Contains("__rhino_doc__", python.Description);
        Assert.Contains("scriptcontext.doc", python.Description);
        Assert.Equal("code", Assert.Single(python.Parameters.GetProperty("required").EnumerateArray()).GetString());
    }
}
