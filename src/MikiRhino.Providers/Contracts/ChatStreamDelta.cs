namespace MikiRhino.Providers.Contracts;

public abstract record ChatStreamDelta;
public sealed record TextDelta(string Text) : ChatStreamDelta;
public sealed record ToolCallDelta(
    int Index,
    string? Id = null,
    string? Name = null,
    string ArgumentsJsonDelta = "",
    string? ThoughtSignature = null) : ChatStreamDelta;
public sealed record UsageDelta(ChatUsage Usage) : ChatStreamDelta;
public sealed record CompletedReason(string Reason) : ChatStreamDelta;
