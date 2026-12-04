using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Tests;

public sealed class NativeRenderRequestTests
{
    [Theory]
    [InlineData("curtain-glass")] [InlineData("white-concrete")] [InlineData("dark-metal")]
    [InlineData("balustrade-glass")] [InlineData("context-mass")] [InlineData("asphalt")]
    [InlineData("park")] [InlineData("water")]
    public void PbrPresetsAreBoundedAndOverrideable(string preset)
    {
        var spec = RenderMaterialSpec.Read(JsonSerializer.SerializeToElement(new { layerNames = new[] { "Tower::Glass" }, preset }));
        Assert.Equal(preset, spec.Name);
        Assert.InRange(spec.Roughness, 0, 1); Assert.InRange(spec.Metallic, 0, 1);
        Assert.InRange(spec.Opacity, 0, 1); Assert.InRange(spec.Ior, 1, 2.5);
        var changed = RenderMaterialSpec.Read(JsonSerializer.SerializeToElement(new { layerNames = new[] { "Tower::Glass" },
            objectIds = new[] { Guid.NewGuid() }, preset, name = "Custom", baseColorHex = "#abcdef", roughness = 0.3,
            metallic = 0.2, opacity = 0.6, ior = 1.7 }));
        Assert.Equal(new RenderMaterialSpec("Custom", "#ABCDEF", 0.3, 0.2, 0.6, 1.7), changed);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"layerNames\":[]}")]
    [InlineData("{\"objectIds\":[\"bad\"]}")]
    [InlineData("{\"layerNames\":[\"x\"],\"baseColorHex\":\"#ZZZZZZ\"}")]
    [InlineData("{\"layerNames\":[\"x\"],\"roughness\":1.1}")]
    [InlineData("{\"layerNames\":[\"x\"],\"ior\":0.9}")]
    [InlineData("{\"layerNames\":[\"x\"],\"unknown\":true}")]
    public void RejectsInvalidMaterialRequests(string json)
    {
        using var parsed = JsonDocument.Parse(json);
        Assert.Throws<InvalidDataException>(() => RenderMaterialSpec.Read(parsed.RootElement));
    }

    [Fact]
    public void ExactCameraAndNamedViewRemainCompatibleWithOldPresets()
    {
        var old = RenderViewRequest.Read(JsonSerializer.SerializeToElement(new { style = "arctic", camera = "iso-ne" }));
        Assert.Equal("iso-ne", old.Camera);
        var view = RenderViewRequest.Read(JsonSerializer.SerializeToElement(new { style = "rendered",
            location = new { x = 100, y = 150, z = 80 }, target = new { x = 0, y = 0, z = 40 },
            lensMm = 42, saveNamedView = "Hero" }));
        Assert.Equal(new RenderViewPoint(100, 150, 80), view.Location);
        Assert.Equal(new RenderViewPoint(0, 0, 40), view.Target);
        Assert.Equal(42, view.LensMm); Assert.Equal("Hero", view.SaveNamedView);
    }

    [Theory]
    [InlineData("{\"location\":{\"x\":1,\"y\":2}}")]
    [InlineData("{\"lensMm\":201}")]
    [InlineData("{\"saveNamedView\":\"iso-ne\"}")]
    [InlineData("{\"location\":{\"x\":1,\"y\":2,\"z\":3},\"target\":{\"x\":1,\"y\":2,\"z\":3}}")]
    public void InvalidCameraRequestsFailBeforeHostWrites(string json)
    {
        using var parsed = JsonDocument.Parse(json);
        Assert.Throws<InvalidDataException>(() => RenderViewRequest.Read(parsed.RootElement));
    }
}
