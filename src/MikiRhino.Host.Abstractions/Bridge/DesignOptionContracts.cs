using System.Text.Json;
using System.Text.Json.Serialization;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record DesignOptionMetricsPayload(double? GfaM2 = null, double? WwrPct = null, double? Far = null,
    int? OpenBimIssues = null, bool? EnvelopeCompliant = null, IReadOnlyDictionary<string, string>? CustomMetrics = null);
public sealed record DesignOptionPayload(string OptionId, string Code, string Title, string Summary,
    string? ThumbnailDataUrl, DesignOptionMetricsPayload Metrics, string SourceKind, string TargetId,
    IReadOnlyDictionary<string, double>? ParameterValues = null, IReadOnlyList<string>? PreviewObjectIds = null);
public sealed record DesignOptionDeltaPayload(string OptionId, double? GfaM2 = null, double? WwrPct = null,
    double? Far = null, int? OpenBimIssues = null);
public sealed record DesignOptionComparisonPayload(string? BestGfaOptionId, string? LowestIssuesOptionId,
    IReadOnlyList<DesignOptionDeltaPayload> Deltas);
public sealed record DesignOptionSetPayload(string SetId, string Title, string? ActiveOptionId, bool IsResolved,
    IReadOnlyList<DesignOptionPayload> Options, string DocumentId, string Resolution, DesignOptionComparisonPayload Comparison) : HostToUiEvent;
public sealed record PreviewDesignOptionRequest(string SetId, string OptionId) : UiToHostRequest;
public sealed record CommitDesignOptionRequest(string SetId, string OptionId) : UiToHostRequest;
public sealed record DiscardDesignOptionsRequest(string SetId) : UiToHostRequest;

/// <summary>Closed, bounded option capabilities shared by bridge and the pure option engine.</summary>
public static class DesignOptionContract
{
    public const int MaximumThumbnailCharacters = 1024 * 1024;
    public const int MaximumPreviewObjects = 256;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, MaxDepth = 16 };

    public static bool Identifier(string? value) => value is { Length: > 0 and <= 128 } &&
        char.IsAsciiLetterOrDigit(value[0]) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') &&
        value is not ("constructor" or "prototype" or "__proto__");
    public static bool Thumbnail(string? value) => value is not null && value.Length <= MaximumThumbnailCharacters &&
        ViewportMarkupAttachment.IsValidPng(value);
    public static bool Text(string? value, int maximum, bool empty = false) => value is not null && value.Length <= maximum &&
        (empty || !string.IsNullOrWhiteSpace(value)) && !value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'));
    public static bool Metrics(DesignOptionMetricsPayload? value) => value is not null &&
        Nonnegative(value.GfaM2) && Nonnegative(value.Far) && Nonnegative(value.WwrPct) && value.WwrPct is not > 100 &&
        value.OpenBimIssues is not < 0 && (value.CustomMetrics is null || value.CustomMetrics.Count <= 16 &&
        value.CustomMetrics.All(x => Text(x.Key, 64) && x.Key is not ("__proto__" or "constructor" or "prototype") && Text(x.Value, 256, true)));

    public static bool Option(DesignOptionPayload? value)
    {
        if (value is null || !Identifier(value.OptionId) || value.Code is not ("A" or "B" or "C" or "D") ||
            !Text(value.Title, 256) || !Text(value.Summary, 2048, true) || value.ThumbnailDataUrl is not null && !Thumbnail(value.ThumbnailDataUrl) ||
            !Metrics(value.Metrics) || !Identifier(value.TargetId)) return false;
        return value.SourceKind switch
        {
            "GrasshopperParameters" => value.PreviewObjectIds is null && value.ParameterValues is { Count: > 0 and <= 32 } parameters &&
                parameters.All(x => Text(x.Key, 128) && x.Key is not ("__proto__" or "constructor" or "prototype") && double.IsFinite(x.Value)),
            "RhinoPreviewGeometry" => value.ParameterValues is null && value.PreviewObjectIds is { Count: > 0 and <= MaximumPreviewObjects } ids &&
                ids.All(x => Guid.TryParse(x, out var id) && id != Guid.Empty) && ids.Select(Guid.Parse).Distinct().Count() == ids.Count,
            _ => false
        };
    }

    public static bool Set(DesignOptionSetPayload? value)
    {
        if (value is null || !Identifier(value.SetId) || !Text(value.Title, 256) ||
            !uint.TryParse(value.DocumentId, out var serial) || serial == 0 || value.DocumentId != serial.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
            value.Options is not { Count: >= 2 and <= 4 } options || !options.All(Option) ||
            options.Select(x => x.OptionId).Distinct(StringComparer.Ordinal).Count() != options.Count ||
            !options.Select(x => x.Code).Order(StringComparer.Ordinal).SequenceEqual(new[] { "A", "B", "C", "D" }.Take(options.Count)) ||
            value.ActiveOptionId is not null && !options.Any(x => x.OptionId == value.ActiveOptionId) ||
            value.Resolution is not ("Pending" or "Committed" or "Discarded" or "Stale") || value.IsResolved != (value.Resolution != "Pending") ||
            value.Resolution == "Committed" && value.ActiveOptionId is null ||
            value.Resolution is "Discarded" or "Stale" && value.ActiveOptionId is not null ||
            value.Comparison is not { } comparison || comparison.Deltas is not { } deltas || deltas.Count != options.Count ||
            deltas.Any(x => x is null) ||
            deltas.Select(x => x.OptionId).Distinct(StringComparer.Ordinal).Count() != options.Count ||
            comparison.BestGfaOptionId is not null && !options.Any(x => x.OptionId == comparison.BestGfaOptionId) ||
            comparison.LowestIssuesOptionId is not null && !options.Any(x => x.OptionId == comparison.LowestIssuesOptionId)) return false;
        return deltas.All(x => options.Any(o => o.OptionId == x.OptionId) && Finite(x.GfaM2) && Finite(x.WwrPct) && Finite(x.Far));
    }

    public static bool SetJson(JsonElement value)
    {
        try { return value.ValueKind == JsonValueKind.Object && value.TryGetProperty("isResolved", out _) &&
            UniqueProperties(value) && Set(value.Deserialize<DesignOptionSetPayload>(Json)); }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException) { return false; }
    }

    public static bool UniqueProperties(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() == value.EnumerateObject().Count() &&
            value.EnumerateObject().All(x => UniqueProperties(x.Value)),
        JsonValueKind.Array => value.EnumerateArray().All(UniqueProperties),
        _ => true
    };
    private static bool Nonnegative(double? value) => value is null || double.IsFinite(value.Value) && value >= 0;
    private static bool Finite(double? value) => value is null || double.IsFinite(value.Value);
}
