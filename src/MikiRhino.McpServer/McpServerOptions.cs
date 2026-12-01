using System.Net;
using MikiRhino.McpServer.Localization;

namespace MikiRhino.McpServer;

public sealed record McpServerOptions
{
    public int Port { get; init; }
    public string BindAddress { get; init; } = "127.0.0.1";
    public bool RequireApprovalForWrites { get; init; } = true;
    public int MaxRequestBytes { get; init; } = 1024 * 1024;
    public int MaxConnections { get; init; } = 32;
    public int MaxSessions { get; init; } = 32;
    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(2);

    public void Validate()
    {
        if (!IPAddress.TryParse(BindAddress, out var address) || !IPAddress.IsLoopback(address) ||
            BindAddress != "127.0.0.1" || Port is < 0 or > 65535 || MaxRequestBytes is < 256 or > 4 * 1024 * 1024 ||
            MaxConnections is < 1 or > 128 || MaxSessions is < 1 or > 128 ||
            RequestTimeout < TimeSpan.FromMilliseconds(100) || RequestTimeout > TimeSpan.FromMinutes(10) ||
            ShutdownTimeout < TimeSpan.FromMilliseconds(100) || ShutdownTimeout > TimeSpan.FromSeconds(10))
            throw McpI18n.Error("mcp.options");
    }
}
