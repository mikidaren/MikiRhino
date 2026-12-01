using System.Text.Json;

namespace MikiRhino.Host.Abstractions;

// Host-owned schemas keep this layer independent of model transports.
public sealed record ToolDescriptor(
    string Name,
    string Description,
    JsonElement Parameters,
    bool ReadOnly = false,
    bool Destructive = false);

public interface IToolRegistry
{
    IReadOnlyList<ToolDescriptor> ListTools();
    Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context);
}
