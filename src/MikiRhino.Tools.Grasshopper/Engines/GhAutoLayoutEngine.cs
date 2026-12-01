using System.Security.Cryptography;
using System.Text;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

public sealed class GhAutoLayoutEngine(GhComponentCatalog? catalog = null)
{
    private const double GroupPadding = 32;
    private readonly GhComponentCatalog _catalog = catalog ?? GhComponentCatalog.Standard;

    public GhLayoutPlan Layout(GhGraphRecipe recipe, double horizontalPadding = 80, double verticalPadding = 36)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(horizontalPadding);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(verticalPadding);
        if (!double.IsFinite(horizontalPadding) || horizontalPadding > 100000)
            throw new ArgumentOutOfRangeException(nameof(horizontalPadding));
        if (!double.IsFinite(verticalPadding) || verticalPadding > 100000)
            throw new ArgumentOutOfRangeException(nameof(verticalPadding));
        new GhRecipeValidator(_catalog).RequireValid(recipe);
        var nodes = recipe.Nodes.Select(n =>
        {
            var definition = _catalog.Components[n.Component];
            return new LayoutNode(n.Id, n.StageId, Math.Max(definition.Width, 30 + 8 * n.NickName.Length), definition.Height);
        }).ToArray();
        return Layout(recipe.Name, recipe.EffectiveStages, nodes, recipe.Wires.Select(w => (w.FromNodeId, w.ToNodeId)),
            horizontalPadding, verticalPadding, includeEmptyStages: false);
    }

    internal sealed record LayoutNode(string Id, string StageId, double Width, double Height);

    internal static GhLayoutPlan Layout(string name, IReadOnlyList<GhRecipeStage> stages, LayoutNode[] nodes,
        IEnumerable<(string From, string To)> wires, double horizontalPadding, double verticalPadding, bool includeEmptyStages)
    {
        var edges = wires.Distinct().ToArray();
        var byId = nodes.ToDictionary(n => n.Id);
        var previous = edges.ToLookup(w => w.To, w => w.From);
        var next = edges.ToLookup(w => w.From, w => w.To);
        var pending = nodes.ToDictionary(n => n.Id, n => previous[n.Id].Count());
        var ready = new Queue<string>(nodes.Select(n => n.Id).Where(id => pending[id] == 0));
        var depth = nodes.ToDictionary(n => n.Id, _ => 0);
        var visited = 0;
        while (ready.TryDequeue(out var id))
        {
            visited++;
            foreach (var target in next[id])
            {
                if (byId[id].StageId == byId[target].StageId)
                    depth[target] = Math.Max(depth[target], depth[id] + 1);
                if (--pending[target] == 0) ready.Enqueue(target);
            }
        }
        if (visited != nodes.Length) throw new InvalidOperationException("gh.recipe.cycle");

        var columns = stages.SelectMany(stage => nodes.Where(n => n.StageId == stage.Id)
            .GroupBy(n => depth[n.Id]).OrderBy(g => g.Key)
            .Select(g => g.OrderBy(n => n.Id, StringComparer.Ordinal).ToArray())).ToArray();
        var rank = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var column in columns)
            for (var i = 0; i < column.Length; i++) rank[column[i].Id] = i;

        void Sweep(IEnumerable<LayoutNode[]> orderedColumns, ILookup<string, string> neighbors)
        {
            foreach (var column in orderedColumns)
            {
                double Barycenter(string id) => neighbors[id].Select(adjacent => (double)rank[adjacent]).DefaultIfEmpty(rank[id]).Average();
                var ordered = column.OrderBy(n => Barycenter(n.Id)).ThenBy(n => n.Id, StringComparer.Ordinal).ToArray();
                ordered.CopyTo(column, 0);
                for (var i = 0; i < column.Length; i++) rank[column[i].Id] = i;
            }
        }
        Sweep(columns.Reverse(), next);
        Sweep(columns, previous);

        var bounds = new Dictionary<string, GhNodeBounds>(StringComparer.Ordinal);
        var groups = new List<GhStageGroupBounds>();
        var x = GroupPadding;
        foreach (var stage in stages)
        {
            var left = x;
            var bottom = 0d;
            var right = left;
            var members = new List<string>();
            foreach (var column in columns.Where(c => c[0].StageId == stage.Id))
            {
                var y = GroupPadding;
                foreach (var node in column)
                {
                    var width = node.Width;
                    bounds[node.Id] = new(x, y, width, node.Height);
                    members.Add(node.Id);
                    right = Math.Max(right, x + width);
                    bottom = Math.Max(bottom, y + node.Height);
                    y += node.Height + verticalPadding;
                }
                x = right + horizontalPadding;
            }
            if (members.Count == 0 && !includeEmptyStages) continue;
            groups.Add(new(stage.Id, stage.Title, stage.ColorHex, new(left - GroupPadding, 0,
                right - left + 2 * GroupPadding, bottom + GroupPadding), members, StableId(name, "group", stage.Id)));
            x = Math.Max(x, right + horizontalPadding) + 2 * GroupPadding;
        }
        return new(bounds, groups);
    }

    internal static Guid StableId(params string[] path)
    {
        // RFC 4122 name-based UUID using the URL namespace and an unambiguous, XML-safe name tuple.
        var ns = new Guid("6ba7b811-9dad-11d1-80b4-00c04fd430c8").ToByteArray(bigEndian: true);
        var name = Encoding.UTF8.GetBytes("MikiRhino/GH/1\0" + string.Join('\0', path));
        var bytes = SHA1.HashData([.. ns, .. name]);
        bytes[6] = (byte)(0x50 | (bytes[6] & 0x0f));
        bytes[8] = (byte)(0x80 | (bytes[8] & 0x3f));
        return new Guid(bytes.AsSpan(0, 16), bigEndian: true);
    }
}
