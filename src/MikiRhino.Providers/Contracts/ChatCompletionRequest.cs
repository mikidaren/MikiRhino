namespace MikiRhino.Providers.Contracts;

public sealed record ChatCompletionRequest(
    IReadOnlyList<ChatMessage> Messages,
    string? SystemPrompt = null,
    IReadOnlyList<ToolDefinition>? Tools = null,
    bool EnablePromptCaching = false,
    int MaxOutputTokens = 4096,
    bool Stream = true);
