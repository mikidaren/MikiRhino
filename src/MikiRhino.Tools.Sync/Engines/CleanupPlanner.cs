using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Tools.Sync.Models;

namespace MikiRhino.Tools.Sync.Engines;

public static class CleanupPlanner
{
    private static readonly JsonSerializerOptions HashJson = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static CleanupPlan Build(SceneAuditInput input, string rulePreset = "clean")
    {
        ArgumentNullException.ThrowIfNull(input);
        if (rulePreset is not ("clean" or "aia" or "iso13567"))
            throw new ArgumentException(SyncMessages.Text("sync.invalidRule"), nameof(rulePreset));
        var report = SceneAuditEngine.Audit(input);
        var parents = input.Layers.Select(x => x.ParentId).ToHashSet();
        var protectedLayers = input.Layers.Where(x => x.IsCurrent || x.IsReference || parents.Contains(x.Id) ||
            string.Equals(x.Name, "Default", StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).ToHashSet();
        var deletes = report.EmptyLayers.Where(x => !protectedLayers.Contains(x)).Order().ToArray();
        var deleted = deletes.ToHashSet();
        var renames = new List<LayerRename>();
        foreach (var siblings in input.Layers.GroupBy(x => x.ParentId).OrderBy(x => x.Key))
        {
            // Reserve even names being deleted or renamed: no target can temporarily alias another layer.
            var reserved = siblings.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var layer in siblings.OrderBy(x => x.Id))
            {
                if (protectedLayers.Contains(layer.Id) || deleted.Contains(layer.Id)) continue;
                var desired = SyncNaming.Layer(layer.Name, rulePreset);
                if (desired == layer.Name) continue;
                var next = Unique(desired, layer.Name, reserved);
                renames.Add(new(layer.Id, layer.Name, next));
            }
        }
        var names = input.Objects.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var objectRenames = new List<ObjectRename>();
        foreach (var obj in input.Objects.OrderBy(x => x.Id))
        {
            if (!obj.CanModify || obj.IsDefinitionObject) continue;
            var desired = SyncNaming.Clean(obj.Name, SyncNaming.Clean(obj.ObjectType, "object") + "-" + obj.Id.ToString("N"));
            if (desired != obj.Name) objectRenames.Add(new(obj.Id, obj.Name, Unique(desired, obj.Name, names)));
        }
        var replacements = new List<BlockConsolidation>();
        foreach (var group in input.Blocks.Where(x => x.CanModify && !string.IsNullOrWhiteSpace(x.GeometrySignature))
                     .GroupBy(x => x.GeometrySignature, StringComparer.Ordinal).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            var blocks = group.OrderBy(x => x.Id).ToArray();
            foreach (var source in blocks.Skip(1))
            {
                var candidate = new BlockConsolidation(source.Id, blocks[0].Id);
                if (!HasCycle(input.Blocks, replacements.Append(candidate))) replacements.Add(candidate);
            }
        }
        var canonical = input with
        {
            Layers = input.Layers.OrderBy(x => x.Id).ToArray(), Objects = input.Objects.OrderBy(x => x.Id).ToArray(),
            Blocks = input.Blocks.OrderBy(x => x.Id).Select(x => x with
            {
                ReferencedDefinitionIds = (x.ReferencedDefinitionIds ?? []).Order().ToArray(),
                InstanceObjectIds = (x.InstanceObjectIds ?? []).Order().ToArray()
            }).ToArray()
        };
        var plan = new CleanupPlan(rulePreset, Hash(canonical), "", renames.OrderBy(x => x.LayerId).ToArray(), deletes,
            objectRenames, replacements.OrderBy(x => x.SourceDefinitionId).ToArray());
        return plan with { PlanHash = Hash(plan) };
    }

    /// <summary>Checks both the submitted operations and the fresh scene; neither a copied hash nor a stale scene is sufficient.</summary>
    public static bool Matches(SceneAuditInput input, CleanupPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.RulePreset is not ("clean" or "aia" or "iso13567")) return false;
        return Hash(plan with { PlanHash = "" }) == plan.PlanHash && Build(input, plan.RulePreset).PlanHash == plan.PlanHash;
    }

    private static string Unique(string desired, string original, HashSet<string> reserved)
    {
        if (string.Equals(desired, original, StringComparison.OrdinalIgnoreCase)) return desired;
        var name = desired;
        for (var n = 2; !reserved.Add(name); n++) name = desired + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return name;
    }

    private static bool HasCycle(IReadOnlyList<SceneBlock> blocks, IEnumerable<BlockConsolidation> replacements)
    {
        var map = replacements.ToDictionary(x => x.SourceDefinitionId, x => x.TargetDefinitionId);
        Guid Target(Guid id) => map.GetValueOrDefault(id, id);
        var graph = blocks.Where(x => !map.ContainsKey(x.Id)).ToDictionary(x => x.Id,
            x => (x.ReferencedDefinitionIds ?? []).Select(Target).ToArray());
        var visited = new HashSet<Guid>();
        var active = new HashSet<Guid>();
        bool Visit(Guid id)
        {
            if (active.Contains(id)) return true;
            if (!visited.Add(id)) return false;
            active.Add(id);
            if (graph.GetValueOrDefault(id, []).Any(Visit)) return true;
            active.Remove(id);
            return false;
        }
        return graph.Keys.Any(Visit);
    }

    private static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, HashJson)))).ToLowerInvariant();
}
