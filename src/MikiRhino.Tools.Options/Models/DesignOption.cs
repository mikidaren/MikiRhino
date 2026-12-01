using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Tools.Options.Models;

public enum DesignOptionSourceKind { GrasshopperParameters, RhinoPreviewGeometry }
public enum DesignOptionResolution { Pending, Committed, Discarded, Stale }
public sealed record DesignOptionMetrics(double? GfaM2 = null, double? WwrPct = null, double? Far = null,
    int? OpenBimIssues = null, bool? EnvelopeCompliant = null, IReadOnlyDictionary<string, string>? CustomMetrics = null)
{
    public DesignOptionMetricsPayload ToPayload() => new(GfaM2, WwrPct, Far, OpenBimIssues, EnvelopeCompliant, CustomMetrics);
}
public sealed record DesignOption(string OptionId, string Code, string Title, string Summary, string? ThumbnailDataUrl,
    DesignOptionMetrics Metrics, DesignOptionSourceKind SourceKind, string TargetId,
    IReadOnlyDictionary<string, double>? ParameterValues = null, IReadOnlyList<string>? PreviewObjectIds = null)
{
    public DesignOptionPayload ToPayload() => new(OptionId, Code, Title, Summary, ThumbnailDataUrl,
        Metrics.ToPayload(), SourceKind.ToString(), TargetId, ParameterValues, PreviewObjectIds);
}
public sealed record DesignOptionSet(string SetId, string Title, string? ActiveOptionId, bool IsResolved, IReadOnlyList<DesignOption> Options)
{
    public DesignOptionResolution Resolution { get; init; } = DesignOptionResolution.Pending;
}
public sealed record DesignOptionComparison(string? BestGfaOptionId, string? LowestIssuesOptionId, IReadOnlyList<DesignOptionDeltaPayload> Deltas);
public sealed record DesignOptionBinding(uint DocumentSerial, string DocumentRevision, string? GrasshopperRuntimeId = null, string? GrasshopperRevision = null);
