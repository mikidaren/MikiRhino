using System.Text.Json;

namespace MikiRhino.Tools.Toolkit.Tests;

public sealed class ToolkitToolDefinitionsTests
{
    [Fact]
    public void PreviewFlagsFailClosedAndAllMutationToolsRemainGated()
    {
        var tools=ToolkitToolDefinitions.ForLocale(); Assert.Equal(9,tools.Count);
        foreach(var tool in tools.Where(t=>t.WriteFlag is not null))
        {
            Assert.True(tool.ForArguments(JsonSerializer.SerializeToElement(new{})).ReadOnly);
            Assert.True(tool.ForArguments(JsonSerializer.SerializeToElement(new{commit=false})).ReadOnly);
            Assert.False(tool.ForArguments(JsonSerializer.SerializeToElement(new{commit=true})).ReadOnly);
            Assert.False(tool.ForArguments(JsonSerializer.SerializeToElement(new{commit="false"})).ReadOnly);
        }
        foreach(var name in new[]{"toolkit_clean_cad_curves","toolkit_deduplicate_blocks","toolkit_build_terrain_mesh"}) Assert.False(tools.Single(t=>t.Name==name).ReadOnly);
        Assert.All(ToolkitToolDefinitions.ForLocale("zh-CN"),t=>Assert.NotEqual(tools.Single(e=>e.Name==t.Name).Description,t.Description));
    }
}
