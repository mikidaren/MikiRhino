using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Sync;
using MikiRhino.Tools.Sync.Engines;
using MikiRhino.Tools.Sync.Models;
using Rhino;

namespace MikiRhino.Plugin.Host;

/// <summary>Five native /sync tools bound to this host, with no model/approval await inside a CAD transaction.</summary>
public sealed class SyncToolsAdapter(RhinoCadHost host, IPreviewConduit preview, string locale = "en")
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private CleanupPlan? _pending;

    public ToolCallResult Invoke(string name, JsonElement arguments, CancellationToken cancellationToken)
    {
        var document = host.BoundDocument();
        cancellationToken.ThrowIfCancellationRequested();
        switch (name)
        {
            case "sync_audit_scene": return Result(SceneAuditEngine.Audit(SyncSceneSnapshot.Capture(document, cancellationToken)));
            case "sync_plan_cleanup":
                var scene = SyncSceneSnapshot.Capture(document, cancellationToken);
                var plan = CleanupPlanner.Build(scene, arguments.TryGetProperty("rulePreset", out var rule) ? rule.GetString()! : "clean");
                host.MonitorPreview(preview.Clear);
                preview.SetPreview(Affected(plan, scene).Where(id => scene.Objects.Any(x => x.Id == id && x.IsValid))
                    .Select(id => new PreviewItem(id, PreviewKind.Modify)));
                _pending = plan;
                return Result(plan);
            case "sync_apply_cleanup": return Apply(arguments.GetProperty("planHash").GetString()!, cancellationToken);
            case "sync_compute_gfa": return Result(SyncGeometryMetrics.Gfa(document, arguments, locale, cancellationToken));
            case "sync_compute_wwr":
                var report = SyncGeometryMetrics.Wwr(document, arguments, locale, cancellationToken);
                if (SyncGeometryMetrics.Boolean(arguments, "highlightViolations", false))
                {
                    host.MonitorPreview(preview.Clear);
                    // Delete is the existing red overlay kind; this read-only diagnostic never deletes geometry.
                    preview.SetPreview(report.ViolatingObjectIds.Select(id => new PreviewItem(id, PreviewKind.Delete)));
                    var threshold = arguments.TryGetProperty("maxWwrThreshold", out var maximum) ? maximum.GetDouble() : 0.45;
                    preview.SetCallouts(DiagnosticHudProjection.Wwr(report, threshold, host.ObjectAnchorM, locale));
                    preview.SetBanner(DiagnosticHudProjection.Text("wwrBanner", locale, report.ViolatingObjectIds.Count));
                }
                return Result(report);
            default: throw HostMessages.Error("host.invalidArguments", locale);
        }
    }

    private ToolCallResult Apply(string hash, CancellationToken token)
    {
        var plan = _pending;
        if (plan is null || !string.Equals(hash, plan.PlanHash, StringComparison.Ordinal)) throw HostMessages.Error("sync.stalePlan", locale);
        host.RequirePreviewUnchanged();
        var doc = host.BoundDocument();
        var before = SyncSceneSnapshot.Capture(doc, token);
        if (!CleanupPlanner.Matches(before, plan)) throw HostMessages.Error("sync.stalePlan", locale);
        SyncBlockConsolidation.Validate(doc, plan.BlockConsolidations, locale);
        var affected = Affected(plan, before);
        SceneAuditInput after;
        ToolCallResult result;
        using (var transaction = host.BeginTransaction(SyncMessages.Text("sync.transactionTitle", locale)))
        {
            foreach (var rename in plan.LayerRenames)
            {
                token.ThrowIfCancellationRequested();
                var layer = doc.Layers.FindId(rename.LayerId) ?? throw HostMessages.Error("sync.applyFailed", locale);
                layer.Name = rename.NewName;
                if (!doc.Layers.Modify(layer, layer.Index, quiet: true) || doc.Layers.FindId(rename.LayerId)?.Name != rename.NewName)
                    throw HostMessages.Error("sync.applyFailed", locale);
            }
            SyncBlockConsolidation.Apply(doc, plan.BlockConsolidations, locale, token);
            foreach (var rename in plan.ObjectRenames)
            {
                token.ThrowIfCancellationRequested();
                var obj = host.FindObject(rename.ObjectId);
                using var attributes = obj.Attributes.Duplicate();
                attributes.Name = rename.NewName;
                if (!doc.Objects.ModifyAttributes(obj.Id, attributes, quiet: true) || host.FindObject(obj.Id).Attributes.Name != rename.NewName)
                    throw HostMessages.Error("sync.applyFailed", locale);
            }
            foreach (var layerId in plan.LayerDeletes)
            {
                token.ThrowIfCancellationRequested();
                // Empty-layer Delete cannot delete hidden objects, definition members, or child layers accidentally.
                if (!doc.Layers.Delete(layerId, quiet: true)) throw HostMessages.Error("sync.applyFailed", locale);
            }
            after = SyncSceneSnapshot.Capture(doc, token);
            if (plan.LayerDeletes.Any(id => after.Layers.Any(x => x.Id == id)) ||
                plan.BlockConsolidations.Any(x => after.Blocks.Any(b => b.Id == x.SourceDefinitionId)))
                throw HostMessages.Error("sync.applyFailed", locale);
            preview.SetPreview(affected.Where(id => after.Objects.Any(x => x.Id == id && x.IsValid))
                .Select(id => new PreviewItem(id, PreviewKind.Modify)));
            result = new(true, JsonSerializer.Serialize(new { appliedPlanHash = hash, modifiedObjectIds = affected,
                deletedLayerIds = plan.LayerDeletes, consolidatedDefinitions = plan.BlockConsolidations,
                audit = SceneAuditEngine.Audit(after) }, JsonOptions), ModifiedIds: affected);
            token.ThrowIfCancellationRequested();
            transaction.Complete();
        }
        _pending = null;
        return result;
    }

    private static Guid[] Affected(CleanupPlan plan, SceneAuditInput scene)
    {
        var layers = plan.LayerRenames.Select(x => x.LayerId).ToHashSet();
        var objects = plan.ObjectRenames.Select(x => x.ObjectId).ToHashSet();
        var changedBlocks = plan.BlockConsolidations.Select(x => x.SourceDefinitionId).ToHashSet();
        bool changed;
        do
        {
            changed = false;
            foreach (var block in scene.Blocks)
                if ((block.ReferencedDefinitionIds ?? []).Any(changedBlocks.Contains)) changed |= changedBlocks.Add(block.Id);
        } while (changed);
        return scene.Objects.Where(x => !x.IsDefinitionObject && (objects.Contains(x.Id) || layers.Contains(x.LayerId) ||
            x.BlockId is { } blockId && changedBlocks.Contains(blockId))).Select(x => x.Id).Distinct().Order().ToArray();
    }

    private static ToolCallResult Result<T>(T payload) => new(true, JsonSerializer.Serialize(payload, JsonOptions));
}
