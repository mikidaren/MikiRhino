using System.Text.Json;

namespace MikiRhino.Providers.Contracts;

public sealed record ToolDefinition(string Name, string Description, JsonElement Parameters);
