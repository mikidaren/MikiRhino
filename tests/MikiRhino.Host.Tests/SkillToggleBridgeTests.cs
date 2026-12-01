using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class SkillToggleBridgeTests
{
    [Fact]
    public void ToggleAndUpdatedMetadataRoundTripWithoutChangingLegacyDefaults()
    {
        var request = new SetSkillEnabledRequest("terrain", false);
        Assert.Equal(request, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("toggle", request)).Request);
        var metadata = new BridgeSkillMetadata("terrain", "/terrain", "Terrain", "地形", "Mesh and slice", "建网切片", Category: "fabrication", Enabled: false);
        var parsed = Assert.IsType<SkillsUpdatedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("skills", new SkillsUpdatedEvent([metadata]))).Event);
        Assert.Equal(metadata, Assert.Single(parsed.Skills));
        var legacy = UiBridgeCodec.ParseEvent("""{"kind":"event","id":"skills","type":"skillsUpdated","payload":{"skills":[{"id":"terrain","slashCommand":"/terrain","name":"Terrain","nameZh":"地形","description":"Mesh","descriptionZh":"建网","scope":"BuiltIn"}]}}""");
        var old = Assert.Single(Assert.IsType<SkillsUpdatedEvent>(legacy.Event).Skills);
        Assert.Equal("general", old.Category); Assert.True(old.Enabled); Assert.False(old.AlwaysOn);
    }

    [Theory]
    [InlineData("""{"skillId":"terrain","enabled":"false"}""")]
    [InlineData("""{"skillId":"terrain","enabled":false,"token":"secret"}""")]
    [InlineData("""{"skillId":"","enabled":false}""")]
    public void RejectsMalformedToggleAndUnknownProperties(string payload)
    {
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest("{\"kind\":\"request\",\"id\":\"toggle\",\"type\":\"setSkillEnabled\",\"payload\":" + payload + "}"));
    }

    [Fact]
    public async Task DisabledIdsPersistAtomicallyAndLegacySettingsRemainEnabled()
    {
        Assert.Empty(JsonSerializer.Deserialize<WorkspaceSettings>("{}")!.DisabledSkillIds);
        var folder = Path.Combine(Path.GetTempPath(), "miki-toggle-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new SettingsStore(Path.Combine(folder, "settings.json"));
            var ids = new List<string> { "terrain", "panelize", "terrain" };
            var settings = new WorkspaceSettings { DisabledSkillIds = ids }; ids.Clear();
            await store.SaveAsync(settings);
            Assert.Equal(new[] { "panelize", "terrain" }, (await store.LoadAsync()).DisabledSkillIds);
            Assert.Single(Directory.GetFiles(folder));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
