using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class MagpieBridgeCodecTests
{
    [Fact]
    public void RequestsAndSanitizedStatusesRoundTrip()
    {
        UiToHostRequest[] requests = [new SetMcpBridgeRequest(true), new SetMcpBridgeAutoStartRequest(false), new StartMcpBridgeRequest(),
            new StopMcpBridgeRequest(), new ProbeMagpieGatewayRequest("http://localhost:8787/v1")];
        foreach (var request in requests)
            Assert.Equal(request, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("req", request)).Request);
        HostToUiEvent[] events = [new McpBridgeStatusEvent(true, false, "http://127.0.0.1:1234/mcp", "Tower.3dm", 42),
            new McpBridgeStatusUpdatedEvent(false, true)];
        foreach (var message in events)
        {
            var json = UiBridgeCodec.SerializeEvent("event", message);
            Assert.Equal(message, UiBridgeCodec.ParseEvent(json).Event);
            Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("auth", json, StringComparison.OrdinalIgnoreCase);
        }
        var gateway = new MagpieGatewayProbedEvent(true, "http://127.0.0.1:8787/v1", [new("default", "architecture", "fallback")]);
        var parsed = Assert.IsType<MagpieGatewayProbedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("gateway", gateway)).Event);
        Assert.Equal(gateway.Models[0], Assert.Single(parsed.Models));
    }

    [Theory]
    [InlineData("token")]
    [InlineData("Token")]
    [InlineData("authScheme")]
    [InlineData("authorization")]
    [InlineData("extra")]
    public void StatusTokenAndUnmappedInjectionIsRejected(string property)
    {
        var json = UiBridgeCodec.SerializeEvent("e", new McpBridgeStatusUpdatedEvent(false, false));
        json = json.Replace("\"running\":false", $"\"{property}\":\"sensitive-native-bearer\",\"running\":false", StringComparison.Ordinal);
        var error = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(json));
        Assert.DoesNotContain("sensitive-native-bearer", error.ToString());
        Assert.Null(typeof(McpBridgeStatus).GetProperty("Token"));
        Assert.Null(typeof(McpBridgeStatusEvent).GetProperty("Token"));
    }

    [Theory]
    [InlineData("https://remote.example/mcp")]
    [InlineData("http://127.1/mcp")]
    [InlineData("http://localhost/mcp?token=secret")]
    public void StatusCannotCarryUnsafeOrCredentialBearingUrls(string url)
    {
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.SerializeEvent("e", new McpBridgeStatusEvent(true, false, url, "Tower", 42)));
    }

    [Fact]
    public async Task SettingsAndHydrationRoundTripAutoStartWithoutPersistingAnyBearer()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "settings.json");
            var settings = new SettingsStore(path);
            Assert.False((await settings.LoadAsync()).AutoStartMcpBridge);
            await settings.SaveAsync(new WorkspaceSettings { AutoStartMcpBridge = true });
            Assert.True((await settings.LoadAsync()).AutoStartMcpBridge);
            Assert.DoesNotContain("token", await File.ReadAllTextAsync(path), StringComparison.OrdinalIgnoreCase);
        }
        finally { dir.Delete(true); }
        var save = new SaveSettingsRequest("MagpieGateway", "http://127.0.0.1:8787/v1", "default", "zh-CN", AutoStartMcpBridge: true);
        Assert.Equal(save, UiBridgeCodec.ParseRequest(UiBridgeCodec.SerializeRequest("s", save)).Request);
        var hydrated = new HydratedEvent("en", new(false, "MagpieGateway", "http://127.0.0.1:8787/v1", "default", AutoStartMcpBridge: true),
            [new("default", "default", "MagpieGateway", "architecture", "fallback")], [], false, "Tower", "m", McpBridge: new(false, true));
        var json = UiBridgeCodec.SerializeEvent("h", hydrated);
        var parsed = Assert.IsType<HydratedEvent>(UiBridgeCodec.ParseEvent(json).Event);
        Assert.True(parsed.SettingsSummary.AutoStartMcpBridge); Assert.True(parsed.McpBridge!.AutoStart);
        Assert.Equal("architecture", parsed.Models[0].Group);
        using var data = JsonDocument.Parse(json);
        Assert.False(data.RootElement.GetProperty("payload").GetProperty("mcpBridge").TryGetProperty("token", out _));
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(json.Replace("\"autoStart\":true", "\"token\":\"secret\",\"autoStart\":true", StringComparison.Ordinal)));
    }
}
