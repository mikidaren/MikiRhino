using System.Globalization;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

/// <summary>Projects bounded, sanitized telemetry. Missing model metrics stay unknown.</summary>
public static class GhWorkbenchProjection
{
    public static void RequireCurrent(GhWorkbenchState? state, string documentId, string runtimeId,
        string? issuedRevision, string currentRevision, bool requireCommitted = false, string locale = "en")
    {
        if (state is not { Available: true } || state.DocumentId != documentId || state.GhDocumentId != runtimeId ||
            string.IsNullOrEmpty(issuedRevision) || issuedRevision != currentRevision) throw GhI18n.Error("gh.documentChanged", locale);
        if (requireCommitted && state.PreviewOnly) throw GhI18n.Error("gh.workbench.applyFirst", locale);
    }

    public static double? SingleScalarMetric(IEnumerable<(string PortName, double Number)> samples)
    {
        var values = samples.Where(sample => !sample.PortName.Equals("out", StringComparison.OrdinalIgnoreCase) && double.IsFinite(sample.Number))
            .Take(2).ToArray();
        return values.Length == 1 ? values[0].Number : null;
    }

    public static string PreviewBanner(GhWorkbenchState state, string locale = "en")
    {
        var metrics = state.Metrics;
        var parts = new List<string> { GhI18n.Text("gh.workbench.preview", locale) };
        if (metrics?.GfaM2 is { } gfa) parts.Add("GFA " + gfa.ToString("0.##", CultureInfo.InvariantCulture) + " m²");
        if (metrics?.WwrPct is { } wwr) parts.Add("WWR " + wwr.ToString("0.##", CultureInfo.InvariantCulture) + "%");
        if (metrics is not null) parts.Add(metrics.SolveTotalMs.ToString("0.##", CultureInfo.InvariantCulture) + " ms");
        var text = string.Join(" · ", parts);
        return text.Length > 160 ? text[..160] : text;
    }

    public static GhWorkbenchState Create(GhGraphSnapshot graph, string documentId, ParameterControlsEvent? card = null,
        IReadOnlyList<GhRecipeStage>? declaredStages = null, IReadOnlyList<string>? bakeTargets = null,
        double? gfaM2 = null, double? wwrPct = null, IEnumerable<string>? secrets = null, string locale = "en")
    {
        if (!GhWorkbenchContractRules.RuntimeId(graph.RuntimeId) || graph.Components.Count > 2000 || graph.Wires.Count > 10000)
            throw GhI18n.Error("gh.graphTooLarge", locale);
        var known = secrets?.ToArray() ?? [];
        string Clean(string value, int limit) => GhSecretScrubber.Scrub(value, known) is var text && text.Length > limit ? text[..limit] : text;
        var definitions = (declaredStages ?? GhRecipeStage.Canonical).ToList();
        foreach (var component in graph.Components)
        {
            var stageId = component.StageId ?? "unassigned";
            if (definitions.All(stage => stage.Id != stageId)) definitions.Add(new(stageId,
                component.StageTitle ?? GhI18n.Text("gh.workbench.ungrouped", locale), "#64748b"));
        }
        var stages = definitions.Select(stage => new GhWorkbenchStage(stage.Id, Clean(stage.Title, 256), stage.ColorHex)).ToArray();
        var ids = graph.Components.Select(component => component.InstanceGuid).ToHashSet();
        var wires = graph.Wires.Where(wire => wire.SourceComponentGuid is { } source && ids.Contains(source) && ids.Contains(wire.TargetComponentGuid))
            .Select(wire => new GhWorkbenchWire(wire.SourceComponentGuid!.Value.ToString("D"), wire.TargetComponentGuid.ToString("D"), wire.TreeModifier.ToString()))
            .Distinct().ToArray();
        var nodes = graph.Components.Select((component, index) => new GhWorkbenchNode(component.InstanceGuid.ToString("D"), Clean(component.Name, 256),
            Clean(component.NickName, 256), component.StageId ?? "unassigned", component.X ?? 40 + 240 * definitions.FindIndex(stage => stage.Id == (component.StageId ?? "unassigned")),
            component.Y ?? 72 + index * 96, component.Health.ToString().ToLowerInvariant(),
            component.SolveTimeMs is >= 0 and var time && double.IsFinite(time) ? time : null,
            (component.OutputTreeBadges ?? []).Take(64).Select(badge => Clean(badge, 256)).ToArray(),
            Clean(string.Join("\n", graph.Diagnostics.Where(diagnostic => diagnostic.InstanceGuid == component.InstanceGuid).Select(diagnostic => diagnostic.Message)), 8192),
            wires.Where(wire => wire.ToGuid == component.InstanceGuid.ToString("D")).Select(wire => wire.FromGuid).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray())).ToArray();
        if (card is not null && (card.TargetId != graph.RuntimeId || card.DocumentId != documentId || card.TargetKind != "Grasshopper"))
            throw GhI18n.Error("gh.documentChanged", locale);
        var cleanCard = card is null ? null : card with { Title = Clean(card.Title, 256), Controls = card.Controls.Select(control => control with
            { Label = Clean(control.Label, 256), Unit = control.Unit is null ? null : Clean(control.Unit, 32) }).ToArray() };
        var groups = cleanCard is null ? [] : stages.Select(stage => new GhStageControlGroup(stage.Id, stage.Title,
            cleanCard.Controls.Where(control => nodes.Any(node => node.Guid == control.Name && node.StageId == stage.Id)).ToArray())).Where(group => group.Controls.Count > 0).ToArray();
        var totalMs = nodes.Sum(node => node.SolveTimeMs ?? 0);
        if (!double.IsFinite(totalMs)) throw GhI18n.Error("gh.graphTooLarge", locale);
        var state = new GhWorkbenchState(true, graph.RuntimeId, Clean(graph.DocumentName, 4096), stages, nodes, wires, groups,
            new(gfaM2 is >= 0 && double.IsFinite(gfaM2.Value) ? gfaM2 : null,
                wwrPct is >= 0 and <= 100 ? wwrPct : null, totalMs, nodes.Count(node => node.Health == "error"), nodes.Count(node => node.Health == "warning")),
            (bakeTargets ?? []).Where(id => Guid.TryParse(id, out var guid) && ids.Contains(guid)).Distinct(StringComparer.Ordinal).ToArray(), documentId, cleanCard);
        _ = UiBridgeCodec.SerializeEvent("projection", new GhWorkbenchUpdatedEvent(state));
        return state;
    }

    public static string RepairPrompt(GhWorkbenchState state, string nodeGuid, string locale = "en")
    {
        var node = state.Nodes.SingleOrDefault(node => Guid.TryParse(nodeGuid, out var id) && Guid.Parse(node.Guid) == id)
            ?? throw GhI18n.Error("gh.documentChanged", locale);
        var upstream = state.Nodes.Where(item => node.UpstreamGuids.Contains(item.Guid, StringComparer.Ordinal))
            .Select(item => new { item.Guid, item.Name, item.NickName, item.TreeBadges });
        return GhI18n.Text("gh.workbench.repairPrompt", locale) + "\n" + System.Text.Json.JsonSerializer.Serialize(new
        {
            state.GhDocumentId, node.Guid, node.Name, node.NickName, node.Health, node.DiagnosticMessage,
            upstream = upstream.ToArray()
        });
    }
}
