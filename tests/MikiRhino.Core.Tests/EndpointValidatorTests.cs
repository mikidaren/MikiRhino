using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;

namespace MikiRhino.Core.Tests;

public sealed class EndpointValidatorTests
{
    [Theory]
    [InlineData("", "endpoint.invalid")]
    [InlineData("not a URL", "endpoint.invalid")]
    [InlineData("/relative", "endpoint.invalid")]
    [InlineData("ftp://example.com", "endpoint.invalid")]
    [InlineData("http://api.openai.com/v1", "endpoint.httpsRequired")]
    [InlineData("http://localhost.example.com", "endpoint.httpsRequired")]
    [InlineData("http://127.0.0.1.example.com", "endpoint.httpsRequired")]
    [InlineData("http://0.0.0.0", "endpoint.httpsRequired")]
    [InlineData("https://user:secret-sentinel@example.com", "endpoint.credentialsNotAllowed")]
    [InlineData("https://@example.com", "endpoint.credentialsNotAllowed")]
    [InlineData("https://example.com?key=secret-sentinel", "endpoint.credentialsNotAllowed")]
    [InlineData("https://example.com?", "endpoint.credentialsNotAllowed")]
    [InlineData("https://example.com#secret-sentinel", "endpoint.credentialsNotAllowed")]
    public void RejectsUnsafeEndpointWithoutEchoingInput(string input, string key)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            EndpointValidator.ValidateAndNormalize(ProviderKind.OpenAiCompatible, input, true));
        Assert.Equal(key, error.Data["i18nKey"]);
        Assert.DoesNotContain("secret-sentinel", error.ToString());
    }

    [Theory]
    [InlineData(ProviderKind.OpenAiCompatible, "https://api.openai.com/v1", "https://api.openai.com/v1")]
    [InlineData(ProviderKind.OpenAiCompatible, "https://example.com", "https://example.com/v1")]
    [InlineData(ProviderKind.MagpieGateway, "http://localhost:8080", "http://localhost:8080/v1")]
    [InlineData(ProviderKind.OpenAiCompatible, "http://127.0.0.1:11434", "http://127.0.0.1:11434/v1")]
    [InlineData(ProviderKind.OpenAiCompatible, "http://[::1]:5000", "http://[::1]:5000/v1")]
    [InlineData(ProviderKind.OpenAiCompatible, "https://example.com/custom/prefix", "https://example.com/custom/prefix")]
    [InlineData(ProviderKind.Anthropic, "https://example.com", "https://example.com/")]
    [InlineData(ProviderKind.Gemini, "https://example.com/v1beta", "https://example.com/v1beta")]
    public void NormalizesOnlyOpenAiRootPaths(ProviderKind kind, string input, string expected) =>
        Assert.Equal(expected, EndpointValidator.ValidateAndNormalize(kind, input, false).AbsoluteUri);

    [Theory]
    [InlineData("Authorization")]
    [InlineData("authorization")]
    [InlineData("Proxy-Authorization")]
    [InlineData("x-api-key")]
    [InlineData("x-goog-api-key")]
    [InlineData("Cookie")]
    [InlineData("Host")]
    public void RejectsCredentialAndRoutingHeaders(string header)
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ProviderEndpointConfig(
            ProviderKind.OpenAiCompatible, "https://example.com", headers:
            new Dictionary<string, string> { [header] = "secret-sentinel" }));
        Assert.Equal("endpoint.invalidHeaders", error.Data["i18nKey"]);
        Assert.DoesNotContain("secret-sentinel", error.ToString());
    }

    [Fact]
    public void MetadataHeadersCannotBeMutatedOrInjectNewLines()
    {
        var headers = new Dictionary<string, string> { ["OpenAI-Project"] = "project-one" };
        var config = new ProviderEndpointConfig(ProviderKind.OpenAiCompatible, "https://example.com", headers: headers);
        headers["OpenAI-Project"] = "changed";
        Assert.Equal("project-one", config.Headers["openai-project"]);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)config.Headers)["Authorization"] = "secret");
        Assert.Throws<InvalidOperationException>(() => new ProviderEndpointConfig(
            ProviderKind.OpenAiCompatible, "https://example.com", headers:
            new Dictionary<string, string> { ["OpenAI-Project"] = "project\r\nAuthorization: secret" }));
    }

    [Fact]
    public void ConfigRoundTripsAndDiagnosticsOmitSensitiveMetadata()
    {
        var config = new ProviderEndpointConfig(ProviderKind.OpenAiCompatible,
            "https://example.com/path-secret", "model-secret", "profile-secret", true,
            new Dictionary<string, string> { ["OpenAI-Project"] = "header-secret" });
        var copy = JsonSerializer.Deserialize<ProviderEndpointConfig>(JsonSerializer.Serialize(config))!;
        Assert.Equal("https://example.com/path-secret", copy.BaseUrl);
        Assert.Equal("model-secret", copy.ModelId);
        Assert.Equal("profile-secret", copy.ProfileId);
        Assert.True(copy.AllowMissingKeyForLoopback);
        Assert.Equal("header-secret", copy.Headers["OpenAI-Project"]);
        Assert.Equal("OpenAiCompatible https://example.com", config.ToString());
        Assert.Equal(config.ToString(), EndpointValidator.RedactForDiagnostics(config));
    }

    [Fact]
    public void LocalizationUsesEnglishDefaultAndChineseWhenRequested()
    {
        Assert.Equal("Remote endpoints require HTTPS.", I18nCatalog.Get("endpoint.httpsRequired"));
        Assert.Equal("Remote endpoints require HTTPS.", I18nCatalog.Get("endpoint.httpsRequired", "fr"));
        Assert.Equal("远程端点必须使用 HTTPS。", I18nCatalog.Get("endpoint.httpsRequired", "zh-CN"));
        Assert.Equal("unknown.key", I18nCatalog.Get("unknown.key"));
    }
}
