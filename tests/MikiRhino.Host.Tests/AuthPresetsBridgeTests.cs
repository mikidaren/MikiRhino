using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Host.Tests;

public sealed class AuthPresetsBridgeTests
{
    [Theory]
    [InlineData("followMagpie", "{}")]
    [InlineData("oauthLogin", "{}")]
    [InlineData("oauthLogout", "{}")]
    [InlineData("discardTestCredential", "{}")]
    [InlineData("openExternalUrl", "{\"url\":\"https://platform.openai.com/api-keys\"}")]
    [InlineData("saveOAuthProfile", "{\"providerId\":\"openai\",\"authorizationEndpoint\":\"https://id.example/authorize\",\"tokenEndpoint\":\"https://id.example/token\",\"clientId\":\"own-public-client\",\"scope\":\"models offline_access\"}")]
    public void NativeAuthCommandsRoundTripWithoutCredentials(string type, string payload)
    {
        var json = "{\"kind\":\"request\",\"id\":\"r\",\"type\":\"" + type + "\",\"payload\":" + payload + "}";
        var request = UiBridgeCodec.ParseRequest(json).Request;
        Assert.Equal(json, UiBridgeCodec.SerializeRequest("r", request));
    }

    [Theory]
    [InlineData("http://platform.openai.com/api-keys")]
    [InlineData("https://platform.openai.com.evil.test/api-keys")]
    [InlineData("https://platform.openai.com/api-keys?next=https://evil.test")]
    [InlineData("https://platform.openai.com@evil.test/api-keys")]
    [InlineData("file:///tmp/login")]
    [InlineData("javascript:alert(1)")]
    public void ExternalNavigationRejectsNonAllowlistedTargets(string url)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new { kind = "request", id = "r", type = "openExternalUrl", payload = new { url } });
        Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(json));
    }

    [Fact]
    public void LoginCannotAcceptBrowserSuppliedTokensOrClientSecrets()
    {
        foreach (var type in new[] { "oauthLogin", "oauthLogout", "followMagpie", "saveOAuthProfile" })
        {
            var json = "{\"kind\":\"request\",\"id\":\"r\",\"type\":\"" + type + "\",\"payload\":{\"accessToken\":\"secret-sentinel\"}}";
            var error = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseRequest(json));
            Assert.DoesNotContain("secret-sentinel", error.ToString());
        }
    }

    [Fact]
    public void OAuthAndMagpieStatusRoundTripRejectsSecretPropertyInjection()
    {
        var status = new SettingsSummary(false, "OpenAiCompatible", "https://api.openai.com/v1", "gpt-4.1",
            OAuthProfile: new("openai", "https://id.example/authorize", "https://id.example/token", "registered-client", "offline_access", "https://api.openai.com/v1"),
            OAuthStatus: new(true, true, "work account", false), MagpieFollowing: false);
        var json = UiBridgeCodec.SerializeEvent("h", new HydratedEvent("en", status, [], [], false, "Document", "m"));
        var parsed = Assert.IsType<HydratedEvent>(UiBridgeCodec.ParseEvent(json).Event);
        Assert.Equal(status, parsed.SettingsSummary);
        foreach (var secretName in new[] { "accessToken", "refreshToken", "apiKey", "clientSecret" })
        {
            var injected = json.Replace("\"signedIn\":true", "\"" + secretName + "\":\"native-secret\",\"signedIn\":true", StringComparison.Ordinal);
            var error = Assert.Throws<InvalidOperationException>(() => UiBridgeCodec.ParseEvent(injected));
            Assert.DoesNotContain("native-secret", error.ToString());
        }
        var gateway = new MagpieGatewayProbedEvent(true, "http://localhost:8787/v1", [], ModelId: "group/custom/route", Following: true);
        Assert.Equal(gateway, Assert.IsType<MagpieGatewayProbedEvent>(UiBridgeCodec.ParseEvent(UiBridgeCodec.SerializeEvent("g", gateway)).Event) with { Models = gateway.Models });
    }
}
