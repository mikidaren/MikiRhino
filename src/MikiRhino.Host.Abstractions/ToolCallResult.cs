namespace MikiRhino.Host.Abstractions;

public sealed record ToolCallResult(
    bool Success,
    string ContentText,
    string? ViewportImageBase64 = null,
    IReadOnlyList<Guid>? CreatedIds = null,
    IReadOnlyList<Guid>? ModifiedIds = null,
    IReadOnlyList<Guid>? DeletedIds = null);
