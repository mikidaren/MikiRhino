using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MikiRhino.Host.Abstractions.Bridge;

public sealed record GhInspectWorkbenchRequest(string? DocumentId = null, string? GhDocumentId = null) : UiToHostRequest;
public sealed record GhDiagnoseNodeRequest(string GhDocumentId, string NodeGuid) : UiToHostRequest;
public sealed record GhBakeOutputsRequest(string GhDocumentId, string? TargetLayer = null, IReadOnlyList<string>? NodeGuids = null) : UiToHostRequest;
public sealed record GhSaveAsSkillRequest(string GhDocumentId, string Slug, string Name, string? NameZh, string Description) : UiToHostRequest
{
    public override string ToString() => nameof(GhSaveAsSkillRequest) + " { Metadata = [REDACTED] }";
}
public sealed record GhWorkbenchUpdatedEvent(GhWorkbenchState State) : HostToUiEvent;
public sealed record GhSkillSavedEvent(bool Ok, string? Slug, string? SkillPath, string Message) : HostToUiEvent;
public sealed record GhWorkbenchStage(string Id, string Title, string ColorHex);
public sealed record GhWorkbenchNode(string Guid, string Name, string NickName, string StageId, double X, double Y,
    string Health, double? SolveTimeMs, IReadOnlyList<string> TreeBadges, string? DiagnosticMessage, IReadOnlyList<string> UpstreamGuids);
public sealed record GhWorkbenchWire(string FromGuid, string ToGuid, string? TreeModifier = null);
public sealed record GhStageControlGroup(string StageId, string StageTitle, IReadOnlyList<ParameterControlItem> Controls);
public sealed record GhWorkbenchMetrics(double? GfaM2, double? WwrPct, double SolveTotalMs, int ErrorCount, int WarningCount);
public sealed record GhWorkbenchState(bool Available, string? GhDocumentId, string? DocumentName,
    IReadOnlyList<GhWorkbenchStage> Stages, IReadOnlyList<GhWorkbenchNode> Nodes, IReadOnlyList<GhWorkbenchWire> Wires,
    IReadOnlyList<GhStageControlGroup> GroupedControls, GhWorkbenchMetrics? Metrics, IReadOnlyList<string> BakeTargetGuids,
    string? DocumentId = null, ParameterControlsEvent? ControlsCard = null, bool PreviewOnly = false)
{
    public static GhWorkbenchState Unavailable(string documentId) => new(false, null, null, [], [], [], [], null, [], documentId);
    public GhWorkbenchState WithoutInteractions(string documentId) => PreviewOnly || DocumentId != documentId
        ? Unavailable(documentId) : this with { ControlsCard = null, GroupedControls = [] };
}

public static class GhWorkbenchContractRules
{
    private static readonly Regex SlugPattern = new(@"\A[a-z0-9][a-z0-9-]{1,48}\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    private static readonly Regex DevicePattern = new(@"\A(?:con|prn|aux|nul|com[1-9]|lpt[1-9])\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    public static bool ValidSlug(string? value) => value is not null && SlugPattern.IsMatch(value) &&
        value is not ("builtin" or "examples" or "system") && !DevicePattern.IsMatch(value);
    public static bool RuntimeId(string? value) => value is { Length: > 0 and <= 20 } &&
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id != 0 && id.ToString(CultureInfo.InvariantCulture) == value;
}

public static partial class UiBridgeCodec
{
    private static bool GhWorkbenchPayload(string type, JsonElement p) => type switch
    {
        "ghInspectWorkbench" => Object(p, Optional("documentId", Id), Optional("ghDocumentId", GhRuntimeId)),
        "ghDiagnoseNode" => Object(p, Required("ghDocumentId", GhRuntimeId), Required("nodeGuid", GuidText)),
        "ghBakeOutputs" => Object(p, Required("ghDocumentId", GhRuntimeId), Optional("targetLayer", x => NonEmptyText(x) && BoundedText(x, 256)),
            Optional("nodeGuids", x => GhGuidArray(x, 200) && x.GetArrayLength() > 0)),
        "ghSaveAsSkill" => Object(p, Required("ghDocumentId", GhRuntimeId), Required("slug", x => Text(x) && GhWorkbenchContractRules.ValidSlug(x.GetString())),
            Required("name", x => NonEmptyText(x) && BoundedText(x, 256)), Optional("nameZh", x => BoundedText(x, 256)),
            Required("description", x => NonEmptyText(x) && BoundedText(x, 4096))),
        "ghWorkbenchUpdated" => Object(p, Required("state", GhWorkbench)),
        "ghSkillSaved" => Object(p, Required("ok", Boolean), Optional("slug", x => Text(x) && GhWorkbenchContractRules.ValidSlug(x.GetString())),
            Optional("skillPath", x => BoundedText(x, 4096)), Required("message", x => BoundedText(x, 4096))),
        _ => false
    };
    private static bool GhRuntimeId(JsonElement value) => Text(value) && GhWorkbenchContractRules.RuntimeId(value.GetString());
    private static bool GhGuidArray(JsonElement value, int limit) => Array(value, GuidText) && value.GetArrayLength() <= limit &&
        value.EnumerateArray().Select(item => System.Guid.Parse(item.GetString()!)).Distinct().Count() == value.GetArrayLength();
    private static bool GhWorkbench(JsonElement p)
    {
        if (!Object(p, Required("available", Boolean), Optional("ghDocumentId", GhRuntimeId), Optional("documentName", x => BoundedText(x, 4096)),
            Required("stages", x => Array(x, GhStage) && x.GetArrayLength() <= 200),
            Required("nodes", x => Array(x, GhNode) && x.GetArrayLength() <= 2000),
            Required("wires", x => Array(x, GhWire) && x.GetArrayLength() <= 10000),
            Required("groupedControls", x => Array(x, GhGroup) && x.GetArrayLength() <= 200), Optional("metrics", GhMetrics),
            Required("bakeTargetGuids", x => GhGuidArray(x, 200)), Optional("documentId", Id), Optional("controlsCard", ParameterCard), Optional("previewOnly", Boolean))) return false;
        var stageIds = p.GetProperty("stages").EnumerateArray().Select(x => x.GetProperty("id").GetString()!).ToArray();
        var nodes = p.GetProperty("nodes").EnumerateArray().ToArray();
        var nodeIds = nodes.Select(x => System.Guid.Parse(x.GetProperty("guid").GetString()!)).ToHashSet();
        var groups = p.GetProperty("groupedControls").EnumerateArray().ToArray();
        var controls = groups.SelectMany(x => x.GetProperty("controls").EnumerateArray()).ToArray();
        if (stageIds.Distinct(StringComparer.Ordinal).Count() != stageIds.Length || nodeIds.Count != nodes.Length ||
            groups.Select(x => x.GetProperty("stageId").GetString()).Distinct(StringComparer.Ordinal).Count() != groups.Length ||
            controls.Length > 32 || controls.Select(x => x.GetProperty("name").GetString()).Distinct(StringComparer.Ordinal).Count() != controls.Length ||
            nodes.Any(x => !stageIds.Contains(x.GetProperty("stageId").GetString(), StringComparer.Ordinal) ||
                x.GetProperty("upstreamGuids").EnumerateArray().Any(id => !nodeIds.Contains(System.Guid.Parse(id.GetString()!)))) ||
            groups.Any(x => !stageIds.Contains(x.GetProperty("stageId").GetString(), StringComparer.Ordinal)) ||
            p.GetProperty("wires").EnumerateArray().Any(x => !nodeIds.Contains(System.Guid.Parse(x.GetProperty("fromGuid").GetString()!)) ||
                !nodeIds.Contains(System.Guid.Parse(x.GetProperty("toGuid").GetString()!))) ||
            p.GetProperty("bakeTargetGuids").EnumerateArray().Any(x => !nodeIds.Contains(System.Guid.Parse(x.GetString()!)))) return false;
        if (p.TryGetProperty("controlsCard", out var card))
        {
            if (!p.TryGetProperty("ghDocumentId", out var ghId) || card.GetProperty("targetKind").GetString() != "Grasshopper" ||
                card.GetProperty("targetId").GetString() != ghId.GetString() || !p.TryGetProperty("documentId", out var doc) ||
                !card.TryGetProperty("documentId", out var cardDoc) || doc.GetString() != cardDoc.GetString()) return false;
            var issued = card.GetProperty("controls").Deserialize<ParameterControlItem[]>(Options)!;
            var grouped = controls.Select(x => x.Deserialize<ParameterControlItem>(Options)!).ToArray();
            if (issued.Length != grouped.Length || !issued.OrderBy(x => x.Name, StringComparer.Ordinal).SequenceEqual(grouped.OrderBy(x => x.Name, StringComparer.Ordinal))) return false;
        }
        else if (controls.Length != 0) return false;
        return p.GetProperty("available").GetBoolean()
            ? p.TryGetProperty("ghDocumentId", out _)
            : nodes.Length == 0 && controls.Length == 0 && !p.TryGetProperty("controlsCard", out _);
    }
    private static bool GhStage(JsonElement p) => Object(p, Required("id", Id), Required("title", x => BoundedText(x, 256)),
        Required("colorHex", x => Text(x) && x.GetString() is { Length: 7 } color && color[0] == '#' && color.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF".AsSpan()) < 0));
    private static bool GhNode(JsonElement p) => Object(p, Required("guid", GuidText), Required("name", x => BoundedText(x, 256)),
        Required("nickName", x => BoundedText(x, 256)), Required("stageId", Id), Required("x", FiniteNumber), Required("y", FiniteNumber),
        Required("health", x => Choice(x, "ok", "warning", "error")), Optional("solveTimeMs", NonNegativeNumber),
        Required("treeBadges", x => Array(x, y => BoundedText(y, 256)) && x.GetArrayLength() <= 64), Optional("diagnosticMessage", x => BoundedText(x, 8192)),
        Required("upstreamGuids", x => GhGuidArray(x, 2000)));
    private static bool GhWire(JsonElement p) => Object(p, Required("fromGuid", GuidText), Required("toGuid", GuidText),
        Optional("treeModifier", x => Choice(x, "None", "Flatten", "Graft", "Simplify")));
    private static bool GhGroup(JsonElement p) => Object(p, Required("stageId", Id), Required("stageTitle", x => BoundedText(x, 256)),
        Required("controls", x => Array(x, ParameterControl) && x.GetArrayLength() <= 32));
    private static bool GhMetrics(JsonElement p) => Object(p, Optional("gfaM2", NonNegativeNumber), Optional("wwrPct", x => NonNegativeNumber(x) && x.GetDouble() <= 100),
        Required("solveTotalMs", NonNegativeNumber), Required("errorCount", Count), Required("warningCount", Count));
}
