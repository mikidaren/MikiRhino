using System.Text.Json;
using MikiRhino.Core.Configuration;

namespace MikiRhino.Providers.Tests;

public sealed class ProviderCredentialDraftStoreTests
{
    private static readonly ProviderEndpointConfig Endpoint = new(ProviderKind.OpenAiCompatible, "https://api.example/v1", "initial");

    [Fact]
    public void TestThenModelChoiceThenSaveConsumesNativeKeyWithoutExposingIt()
    {
        var drafts = new ProviderCredentialDraftStore();
        drafts.Stage(Endpoint, "native-staged-secret");
        var nextModel = new ProviderEndpointConfig(Endpoint.Kind, Endpoint.BaseUrl + "/", "chosen/model");
        Assert.Equal("native-staged-secret", drafts.Peek(nextModel));
        Assert.Equal("native-staged-secret", drafts.Peek(nextModel)); // A second connection test can reuse it.
        var save = drafts.Take();
        Assert.Equal("native-staged-secret", save(nextModel));
        Assert.Null(drafts.Take()(Endpoint));
        Assert.DoesNotContain("native-staged-secret", JsonSerializer.Serialize(drafts));
        Assert.DoesNotContain("native-staged-secret", drafts.ToString());
    }

    [Fact]
    public void CredentialNeverCrossesProviderOriginOrPathAndDiscardClearsIt()
    {
        var drafts = new ProviderCredentialDraftStore();
        drafts.Stage(Endpoint, "secret");
        Assert.Null(drafts.Peek(new(ProviderKind.Anthropic, Endpoint.BaseUrl)));
        Assert.Null(drafts.Peek(new(Endpoint.Kind, "https://elsewhere.example/v1")));
        Assert.Null(drafts.Peek(new(Endpoint.Kind, Endpoint.BaseUrl + "/other")));
        drafts.Clear();
        Assert.Null(drafts.Take()(Endpoint));
    }

    [Fact]
    public void FiveMinuteExpiryAppliesToReprobesAndCapturedSave()
    {
        var clock = new Clock();
        var drafts = new ProviderCredentialDraftStore(clock);
        drafts.Stage(Endpoint, "secret");
        var save = drafts.Take();
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Null(save(Endpoint));
        drafts.Stage(Endpoint, "replacement");
        clock.Now = clock.Now.AddMinutes(5);
        Assert.Null(drafts.Peek(Endpoint));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
