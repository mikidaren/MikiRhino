using System.Text.Json;
using MikiRhino.McpServer.Localization;

namespace MikiRhino.McpServer.Tests;

public sealed class McpClientSnippetBuilderTests
{
    [Fact]
    public void DefaultsToMaskedCredentialAndExplicitCopyPreservesConfig()
    {
        var endpoint = new Uri("http://127.0.0.1:12345/mcp");
        const string token = "test-token-with-secret";
        var masked = McpClientSnippetBuilder.Build(endpoint, token);
        Assert.DoesNotContain(token, masked);
        using var hidden = JsonDocument.Parse(masked);
        Assert.Equal("Bearer <MCP_BEARER_TOKEN>", Header(hidden));
        using var full = JsonDocument.Parse(McpClientSnippetBuilder.Build(endpoint, token, includeToken: true));
        Assert.Equal("Bearer " + token, Header(full));
        Assert.Equal(endpoint.AbsoluteUri, full.RootElement.GetProperty("mcpServers").GetProperty("miki-rhino").GetProperty("url").GetString());
    }

    [Theory]
    [InlineData("http://remote.example:1234/mcp")]
    [InlineData("http://127.0.0.1:1234/mcp?token=secret")]
    [InlineData("http://user:secret@127.0.0.1:1234/mcp")]
    [InlineData("http://127.0.0.1:1234/other")]
    public void RejectsConfigOutsideBoundEndpoint(string endpoint) =>
        Assert.Throws<InvalidOperationException>(() => McpClientSnippetBuilder.Build(new Uri(endpoint), "secret"));

    [Fact]
    public void MessagesHaveEnglishAndChineseTranslations()
    {
        var error = McpI18n.Error("mcp.options");
        Assert.Equal("mcp.options", error.Data["i18nKey"]);
        Assert.NotEqual(error.Message, McpI18n.Text("mcp.options", "zh-CN"));
    }

    private static string? Header(JsonDocument document) => document.RootElement.GetProperty("mcpServers").GetProperty("miki-rhino")
        .GetProperty("headers").GetProperty("Authorization").GetString();
}
