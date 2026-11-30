namespace MikiRhino.Providers.Contracts;

public abstract record ChatContentPart;
public sealed record TextPart(string Text) : ChatContentPart;
public sealed record ImageDataPart(string MediaType, string Base64Data) : ChatContentPart;
public sealed record ToolUsePart(string Id, string Name, string ArgumentsJson, string? ThoughtSignature = null) : ChatContentPart;
public sealed record ToolResultPart(string ToolCallId, string Content, bool IsError = false) : ChatContentPart;
