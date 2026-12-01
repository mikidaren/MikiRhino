using System.Text.Json;
using MikiRhino.McpServer.Localization;

namespace MikiRhino.McpServer;

public static class McpClientSnippetBuilder
{
    public static string Build(Uri endpoint, string bearerToken, bool includeToken = false)
    {
        if (endpoint is null || !endpoint.IsAbsoluteUri || endpoint.Scheme != "http" || endpoint.Host != "127.0.0.1" ||
            endpoint.AbsolutePath != "/mcp" || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0 || endpoint.UserInfo.Length != 0 ||
            string.IsNullOrWhiteSpace(bearerToken)) throw McpI18n.Error("mcp.options");
        return JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object>
            {
                ["miki-rhino"] = new { url = endpoint.AbsoluteUri, headers = new Dictionary<string, string>
                { ["Authorization"] = "Bearer " + (includeToken ? bearerToken : "<MCP_BEARER_TOKEN>") } }
            }
        }, new JsonSerializerOptions { WriteIndented = true });
    }
}
