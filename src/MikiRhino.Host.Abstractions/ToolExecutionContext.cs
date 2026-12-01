namespace MikiRhino.Host.Abstractions;

public sealed record ToolExecutionContext(uint DocumentSerial, CancellationToken CancellationToken = default);
