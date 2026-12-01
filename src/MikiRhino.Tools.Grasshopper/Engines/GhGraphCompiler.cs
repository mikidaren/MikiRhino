using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

public sealed class GhGraphCompiler(GhComponentCatalog? catalog = null)
{
    private readonly GhComponentCatalog _catalog = catalog ?? GhComponentCatalog.Standard;

    public GhLiveBuildPlan CompileToLivePlan(GhGraphRecipe recipe, GhLayoutPlan layout)
    {
        new GhRecipeValidator(_catalog).RequireValid(recipe);
        ValidateLayout(recipe, layout);
        var nodes = recipe.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal).Select(n => new GhLiveNode(n,
            GhAutoLayoutEngine.StableId(recipe.Name, "node", n.Id), _catalog.Components[n.Component].TypeGuid, layout.Nodes[n.Id])).ToArray();
        var types = nodes.ToDictionary(n => n.Node.Id, n => _catalog.Components[n.Node.Component]);
        // Source order is significant when multiple wires feed one input.
        var wires = recipe.Wires.Select(w => new GhLiveWire(w,
            Index(types[w.FromNodeId].Outputs, w.FromOutput), Index(types[w.ToNodeId].Inputs, w.ToInput))).ToArray();
        return new(GhAutoLayoutEngine.StableId(recipe.Name, "document"), recipe, nodes, wires, layout.Groups);
    }

    public string CompileToGhx(GhGraphRecipe recipe, GhLayoutPlan layout)
    {
        var archive = new GhxArchiveWriter(CompileToLivePlan(recipe, layout), layout, _catalog).Write();
        using var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.Entitize }))
            archive.WriteTo(writer);
        return text.ToString();
    }

    public GhGraphRecipe ReadRecipe(string xml, string locale = "en")
    {
        var archive = GhxGraphParser.LoadArchive(xml, locale);
        try
        {
            var meta = archive.Root?.Element("chunks")?.Elements("chunk").SingleOrDefault(e => (string?)e.Attribute("name") == "MikiRecipe");
            T Read<T>(string field)
            {
                var item = meta?.Element("items")?.Elements("item").SingleOrDefault(e => (string?)e.Attribute("name") == field);
                using var document = JsonDocument.Parse(item?.Value ?? "", new JsonDocumentOptions { MaxDepth = GhRecipeJson.MaximumDepth });
                return GhRecipeJson.Read<T>(document.RootElement);
            }
            var recipe = Read<GhGraphRecipe>("Recipe");
            var layout = Read<GhLayoutPlan>("Layout");
            // Never overwrite manual edits with an embedded recipe that describes an older graph.
            var expected = GhxGraphParser.LoadArchive(CompileToGhx(recipe, layout), locale);
            if (!XNode.DeepEquals(archive.Root, expected.Root)) throw GhI18n.Error("gh.graphUnmanaged", locale);
            return recipe;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException)
        { throw GhI18n.Error("gh.graphUnmanaged", locale); }
    }

    public static Guid PortId(Guid nodeId, bool input, int index) => GhAutoLayoutEngine.StableId(nodeId.ToString("D"),
        input ? "input" : "output", index.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static int Index(IReadOnlyList<GhPortDefinition> ports, string name)
    {
        for (var i = 0; i < ports.Count; i++)
            if (ports[i].PortName == name) return i;
        throw GhI18n.Error("gh.recipe.port");
    }

    private void ValidateLayout(GhGraphRecipe recipe, GhLayoutPlan? layout)
    {
        static void Invalid() => throw GhI18n.Error("gh.recipe.layout");
        static bool Valid(GhNodeBounds? b) => b is not null && Math.Abs(b.X) <= 1e8 && Math.Abs(b.Y) <= 1e8
            && b.Width is > 0 and <= 1e8 && b.Height is > 0 and <= 1e8;
        static bool Overlap(GhNodeBounds a, GhNodeBounds b) => a.X < b.X + b.Width && b.X < a.X + a.Width
            && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
        static bool Contains(GhNodeBounds a, GhNodeBounds b) => a.X <= b.X && a.Y <= b.Y
            && a.X + a.Width >= b.X + b.Width && a.Y + a.Height >= b.Y + b.Height;

        if (layout?.Nodes is null || layout.Groups is null || layout.Nodes.Count != recipe.Nodes.Count)
            throw GhI18n.Error("gh.recipe.layout");
        var boxes = new List<GhNodeBounds>();
        foreach (var node in recipe.Nodes)
        {
            var definition = _catalog.Components[node.Component];
            if (!layout.Nodes.TryGetValue(node.Id, out var box) || !Valid(box)
                || box.Width < definition.Width || box.Height < definition.Height || boxes.Any(b => Overlap(b, box))) Invalid();
            boxes.Add(box!);
        }
        var members = recipe.Nodes.ToLookup(n => n.StageId, n => n.Id);
        var stages = recipe.EffectiveStages.Where(s => members.Contains(s.Id)).ToArray();
        if (stages.Length != layout.Groups.Count) Invalid();
        for (var i = 0; i < stages.Length; i++)
        {
            var stage = stages[i];
            var group = layout.Groups[i];
            if (group is null || group.StageId != stage.Id || group.Title != stage.Title || group.ColorHex != stage.ColorHex
                || group.InstanceGuid != GhAutoLayoutEngine.StableId(recipe.Name, "group", stage.Id) || !Valid(group.Bounds)
                || group.NodeIds is null || group.NodeIds.Count != members[stage.Id].Count()
                || !members[stage.Id].ToHashSet().SetEquals(group.NodeIds)
                || group.NodeIds.Any(id => !Contains(group.Bounds, layout.Nodes[id]))
                || i > 0 && layout.Groups[i-1].Bounds.X + layout.Groups[i-1].Bounds.Width > group.Bounds.X) Invalid();
        }
        foreach (var wire in recipe.Wires)
        {
            var source = layout.Nodes[wire.FromNodeId];
            if (source.X + source.Width >= layout.Nodes[wire.ToNodeId].X) Invalid();
        }
    }
}
