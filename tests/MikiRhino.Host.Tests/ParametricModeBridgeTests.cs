using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class ParametricModeBridgeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ModeRoundTripsWithoutChangingExistingPromptOptions(bool enabled)
    {
        var request = new SendPromptRequest("Tower", true, "/grasshopper", IncludeSelection: false, ParametricMode: enabled);
        var json = UiBridgeCodec.SerializeRequest("r", request);
        Assert.Equal(request, UiBridgeCodec.ParseRequest(json).Request);
    }

    [Fact]
    public void LegacyRequestDefaultsToDirectMode()
    {
        var parsed = UiBridgeCodec.ParseRequest("""{"kind":"request","id":"r","type":"sendPrompt","payload":{"text":"Tower","architecturalMode":true}}""");
        Assert.False(Assert.IsType<SendPromptRequest>(parsed.Request).ParametricMode);
    }

    [Theory]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("null")]
    public void ModeRejectsNonBooleanPayloads(string value)
    {
        var json = """{"kind":"request","id":"r","type":"sendPrompt","payload":{"text":"Tower","architecturalMode":true,"parametricMode":VALUE}}""".Replace("VALUE", value, StringComparison.Ordinal);
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(json));
    }
}
