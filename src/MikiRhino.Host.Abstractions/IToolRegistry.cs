using System.Text.Json;

namespace MikiRhino.Host.Abstractions;

// Host-owned schemas keep this layer independent of model transports.
public sealed record ToolDescriptor(
    string Name,
    string Description,
    JsonElement Parameters,
    bool ReadOnly = false,
    bool Destructive = false,
    string? WriteFlag = null)
{
    // Only an absent flag or the literal false selects inspection. Malformed values fail closed.
    public ToolDescriptor ForArguments(JsonElement arguments) => WriteFlag is not null &&
        arguments.ValueKind == JsonValueKind.Object &&
        arguments.EnumerateObject().Where(p => p.NameEquals(WriteFlag)).All(p => p.Value.ValueKind == JsonValueKind.False)
        ? this with { ReadOnly = true, Destructive = false } : this;
}

public interface IToolRegistry
{
    IReadOnlyList<ToolDescriptor> ListTools();
    Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context);
}
