using MikiRhino.Agent.Metering;
using MikiRhino.Host.Abstractions;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Session;

public sealed record ModelingSessionEvents
{
    public Action<string, string>? TextDelta { get; init; }
    public Action<string, ChatMessage>? MessageCommitted { get; init; }
    public Action<string, string>? ToolStarted { get; init; }
    public Action<string, string, ToolCallResult>? ToolCompleted { get; init; }
    public Action<ModelingRunMetrics>? MetricsUpdated { get; init; }
    public Action<string>? StatusChanged { get; init; }
}

public sealed record ModelingSessionResult(string Outcome, ModelingRunMetrics Metrics, bool ToolCompletionUnknown);
