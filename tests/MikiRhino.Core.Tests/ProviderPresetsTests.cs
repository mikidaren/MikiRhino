using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;

namespace MikiRhino.Core.Tests;

public sealed class ProviderPresetsTests
{
    [Theory]
    [InlineData("magpie-gateway", ProviderKind.MagpieGateway, "http://127.0.0.1:8787/v1", "default", false)]
    [InlineData("openai", ProviderKind.OpenAiCompatible, "https://api.openai.com/v1", "gpt-4.1", true)]
    [InlineData("opencode-go", ProviderKind.OpenAiCompatible, "https://opencode.ai/zen/go/v1", "deepseek-v4-pro", true)]
    [InlineData("opencode-zen", ProviderKind.OpenAiCompatible, "https://opencode.ai/zen/v1", "opencode/claude-sonnet-5", true)]
    [InlineData("deepseek", ProviderKind.OpenAiCompatible, "https://api.deepseek.com/v1", "deepseek-chat", true)]
    [InlineData("anthropic", ProviderKind.Anthropic, "https://api.anthropic.com/v1", "claude-sonnet-4-6", true)]
    [InlineData("gemini", ProviderKind.Gemini, "https://generativelanguage.googleapis.com/v1beta", "gemini-3.5-flash-lite", true)]
    [InlineData("openrouter", ProviderKind.OpenAiCompatible, "https://openrouter.ai/api/v1", "anthropic/claude-sonnet-4", true)]
    [InlineData("qwen-cn", ProviderKind.OpenAiCompatible, "https://dashscope.aliyuncs.com/compatible-mode/v1", "qwen-plus", true)]
    [InlineData("qwen", ProviderKind.OpenAiCompatible, "https://dashscope-intl.aliyuncs.com/compatible-mode/v1", "qwen-plus", true)]
    [InlineData("moonshot", ProviderKind.OpenAiCompatible, "https://api.moonshot.cn/v1", "moonshot-v1-auto", true)]
    [InlineData("zhipu", ProviderKind.OpenAiCompatible, "https://open.bigmodel.cn/api/paas/v4", "glm-4.5", true)]
    [InlineData("siliconflow", ProviderKind.OpenAiCompatible, "https://api.siliconflow.cn/v1", "deepseek-ai/DeepSeek-V3", true)]
    [InlineData("volcengine-ark", ProviderKind.OpenAiCompatible, "https://ark.cn-beijing.volces.com/api/v3", "doubao-1-5-pro-32k", true)]
    [InlineData("ollama", ProviderKind.OpenAiCompatible, "http://localhost:11434/v1", "qwen3:8b", false)]
    [InlineData("lmstudio", ProviderKind.OpenAiCompatible, "http://127.0.0.1:1234/v1", "local-model", false)]
    public void PreservesRequestedDefaults(string id, ProviderKind kind, string baseUrl, string model, bool requiresKey)
    {
        var preset = Assert.Single(ProviderPresets.All, row => row.Id == id);
        Assert.Equal(kind, preset.ProviderKind);
        Assert.Equal(baseUrl, preset.DefaultBaseUrl);
        Assert.Equal(model, preset.SuggestedModelId);
        Assert.Equal(requiresKey, preset.RequiresApiKey);
        Assert.Equal(baseUrl, EndpointValidator.ValidateAndNormalize(kind, baseUrl, !requiresKey).AbsoluteUri);
    }

    [Fact]
    public void MatrixHasSixteenUniqueBilingualPresetsAndHttpsConsoleLinks()
    {
        Assert.Equal(16, ProviderPresets.All.Count);
        Assert.Equal(16, ProviderPresets.All.Select(row => row.Id).Distinct(StringComparer.Ordinal).Count());
        foreach (var preset in ProviderPresets.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Label));
            Assert.False(string.IsNullOrWhiteSpace(preset.LabelZh));
            Assert.Contains(preset.Category, new[] { "recommended", "global", "china", "local" });
            Assert.Contains(preset.AuthMode, new[] { "apiKey", "magpie", "local", "oauthOrApiKey" });
            if (!preset.RequiresApiKey)
            {
                Assert.True(new Uri(preset.DefaultBaseUrl).IsLoopback);
                Assert.Contains(preset.AuthMode, new[] { "magpie", "local" });
            }
            else
            {
                var docs = new Uri(Assert.IsType<string>(preset.DocsUrl));
                Assert.Equal("https", docs.Scheme);
                Assert.Empty(docs.UserInfo);
                Assert.Empty(docs.Query);
                Assert.Empty(docs.Fragment);
            }
        }
        Assert.Equal("oauthOrApiKey", ProviderPresets.All.Single(row => row.Id == "openai").AuthMode);
        Assert.Equal("recommended", ProviderPresets.All.Single(row => row.Id == "magpie-gateway").Category);
    }

    [Fact]
    public void LegacyPresetJsonAndConstructorKeepOptionalMetadataDefaults()
    {
        const string json = """{"id":"old","label":"Old","labelZh":"旧","providerKind":"OpenAiCompatible","defaultBaseUrl":"https://example.test/v1","suggestedModelId":"model","requiresApiKey":true}""";
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var preset = JsonSerializer.Deserialize<ProviderPreset>(json, options)!;
        Assert.Equal("global", preset.Category);
        Assert.Equal("apiKey", preset.AuthMode);
        Assert.Null(preset.DocsUrl);
        Assert.Null(preset.Badge);
        Assert.Null(preset.BadgeZh);
        Assert.Equal(preset, new ProviderPreset("old", "Old", "旧", ProviderKind.OpenAiCompatible, "https://example.test/v1", "model", true));
    }
}
