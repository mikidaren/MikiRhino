using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

// GH_IO's XML format stores typed items and named, optionally indexed chunks with explicit counts.
internal sealed partial class GhxArchiveWriter(GhLiveBuildPlan plan, GhLayoutPlan layout, GhComponentCatalog catalog)
{
    private readonly Dictionary<string, GhLiveNode> _nodes = plan.Nodes.ToDictionary(n => n.Node.Id);
    private readonly ILookup<(string, int), GhLiveWire> _sources = plan.Wires.ToLookup(w => (w.Wire.ToNodeId, w.ToIndex));

    internal XElement Write()
    {
        var objects = plan.Nodes.Select(NodeObject).Concat(plan.Groups.Select(GroupObject)).ToArray();
        for (var i = 0; i < objects.Length; i++) objects[i].SetAttributeValue("index", i);
        var properties = Chunk("DefinitionProperties",
            [Item("Name", plan.Recipe.Name), Item("Description", plan.Recipe.Description), Typed("Date", "date", 8, DateTime.UnixEpoch.Ticks)],
            [Chunk("Projection", [Typed("Target", "drawing_point", 30, Point(10, 10)), Typed("Zoom", "single", 5, 1)])]);
        var definition = Chunk("Definition", [Version("plugin_version", 1, 0, 8)],
            [Chunk("DocumentHeader", [Item("DocumentID", plan.DocumentId), Item("Preview", "Shaded")]), properties,
             Chunk("RcpLayout", [Item("GroupCount", 0)]), Chunk("DefinitionObjects", [Item("ObjectCount", objects.Length)], objects)]);
        var metadata = Chunk("MikiRecipe", [Item("Recipe", JsonSerializer.Serialize(plan.Recipe, GhRecipeJson.Options)),
            Item("Layout", JsonSerializer.Serialize(layout, GhRecipeJson.Options))]);
        return new("Archive", new XAttribute("name", "Root"), Table("items", [Version("ArchiveVersion", 0, 2, 2)]),
            Table("chunks", [definition, metadata]));
    }

    private XElement NodeObject(GhLiveNode live)
    {
        var node = live.Node;
        var definition = catalog.Components[node.Component];
        var items = Identity(live.InstanceGuid, definition.Name, node.NickName);
        items.Add(Item("MikiNodeId", node.Id));
        var children = new List<XElement> { Attributes(live.Bounds, node.Component is "NumberSlider" or "Panel" or "BooleanToggle") };
        if (definition.IsStandalone)
        {
            AddSources(items, node.Id, 0);
            if (node.Slider is { } s)
                children.Add(Chunk("Slider", [Item("Min", s.Min), Item("Max", s.Max), Item("Value", s.Value),
                    Item("Digits", s.Decimals), Item("Interval", 0)]));
            if (node.Component == "BooleanToggle") items.Add(Item("ToggleValue", node.ToggleValue ?? false));
            if (node.Component == "Panel") items.Add(Item("UserText", node.PanelText ?? ""));
            if (node.Component == "GeometryPipeline")
            {
                items.Add(Item("TypeFilter", 1073741885)); // GH_GeometryPipeline.TotalFilter
                items.Add(Item("SublayerFiltering", true));
                items.Add(Item("LayerFilter", node.RhinoBinding?.LayerName is { } layer ? LiteralLayerFilter(layer) : "*"));
            }
            else if (node.RhinoBinding is { Kind: GhBindingKind.ObjectIds, ObjectIds: { } ids })
            {
                var entries = ids.Select(id => node.Component == "CurveParam"
                    ? new[] { Item("RefID", Guid.Parse(id)), Item("EdgeIndex", -1) } : [Item("RefID", Guid.Parse(id))]);
                children.Add(Persistent(entries));
            }
            else if (node.RhinoBinding is not null) throw GhI18n.Error("gh.recipe.exportBinding");
        }
        else
        {
            var variable = definition.Inputs.Concat(definition.Outputs).Any(p => p.ArchiveTypeId.HasValue);
            var ports = new List<XElement>();
            var types = new List<XElement>();
            foreach (var input in new[] { true, false })
            {
                var portDefs = input ? definition.Inputs : definition.Outputs;
                var side = input ? "Input" : "Output";
                types.Add(Item(side + "Count", portDefs.Count));
                for (var i = 0; i < portDefs.Count; i++)
                {
                    var port = portDefs[i];
                    var id = GhGraphCompiler.PortId(live.InstanceGuid, input, i);
                    var data = Identity(id, port.PortName, port.LegacyArchiveNickName ?? port.NickName ?? port.PortName);
                    data.Add(Item("Optional", port.Optional));
                    if (port.Access != GhPortAccess.Item) data.Add(Item("Access", (int)port.Access));
                    if (input) AddSources(data, node.Id, i);
                    else data.Add(Item("SourceCount", 0));
                    if (node.Component == "Python3Script" && port.PortName != "out")
                    {
                        data.AddRange([Item("ScriptParameterVersion", 1), Item("ScriptParamAccess", 0),
                            Item("AllowTreeAccess", input), Item("ShowTypeHints", true),
                            Item("TypeHintID", new Guid("1c282eeb-dd16-439f-94e4-7d92b542fe8b"))]);
                    }
                    var portChildren = new List<XElement> { Attributes(live.Bounds, false) };
                    if (input && DefaultData(node.Component, port.PortName) is { } defaults)
                        portChildren.Add(Persistent([defaults]));
                    var name = variable ? side + "Param" : input ? "param_input" : "param_output";
                    ports.Add(Chunk(name, data, portChildren, i));
                    if (variable) types.Add(Item(side + "Id", port.ArchiveTypeId!.Value, i));
                }
            }
            if (variable) children.Add(Chunk("ParameterData", types, ports));
            else children.AddRange(ports);
            if (node.Component == "ListItem") items.Add(Item("BaseOutputIndex", 0));
            if (node.Component == "Python3Script")
            {
                items.AddRange([Item("ScriptComponentVersion", 2), Item("UsingStandardOutputParam", true),
                    Item("GraftStandardOutputLines", true), Item("MarshInputs", true), Item("MarshOutputs", true), Item("MarshGuids", false)]);
                // A portable archive has no independently captured Rhino document. Geometry-only scripts
                // may run on recipe inputs; the live builder supplies and verifies a concrete document serial.
                var code = GhPythonSource.Bind(node.ScriptCode ?? "", "__rhino_doc__ = None");
                var source = Convert.ToBase64String(Encoding.UTF8.GetBytes(code));
                children.Add(Chunk("Script", [Item("Text", source), Item("Title", node.NickName)],
                    [Chunk("LanguageSpec", [Item("Taxon", "*.*.python"), Item("Version", "3.*")])]));
            }
        }
        return Chunk("Object", [Item("GUID", live.TypeGuid), Item("Name", definition.Name)], [Chunk("Container", items, children)]);
    }

    private void AddSources(List<XElement> items, string targetId, int index)
    {
        var sources = _sources[(targetId, index)].ToArray();
        items.Add(Item("SourceCount", sources.Length));
        for (var i = 0; i < sources.Length; i++)
        {
            var wire = sources[i];
            var source = _nodes[wire.Wire.FromNodeId];
            var id = catalog.Components[source.Node.Component].IsStandalone ? source.InstanceGuid
                : GhGraphCompiler.PortId(source.InstanceGuid, false, wire.FromIndex);
            items.Add(Item("Source", id, i));
        }
        switch (sources.FirstOrDefault()?.Wire.TreeModifier)
        {
            case GhTreeModifier.Flatten: items.Add(Item("Mapping", 1)); break;
            case GhTreeModifier.Graft: items.Add(Item("Mapping", 2)); break;
            case GhTreeModifier.Simplify: items.Add(Item("SimplifyData", true)); break;
        }
    }

    private XElement GroupObject(GhStageGroupBounds group)
    {
        var items = Identity(group.InstanceGuid, "Group", group.Title);
        var rgb = Convert.FromHexString(group.ColorHex[1..]);
        items.AddRange([Item("MikiStageId", group.StageId), Item("Border", 1),
            Colour("Colour", $"150;{rgb[0]};{rgb[1]};{rgb[2]}"), Item("ID_Count", group.NodeIds.Count)]);
        items.AddRange(group.NodeIds.Select((id, i) => Item("ID", _nodes[id].InstanceGuid, i)));
        return Chunk("Object", [Item("GUID", GhComponentCatalog.GroupType), Item("Name", "Group")],
            [Chunk("Container", items, [Attributes(group.Bounds, true)])]);
    }

    private static string LiteralLayerFilter(string layer) => string.Concat(layer.Select(c => c switch
        { '[' => "[[]", '*' => "[*]", '?' => "[?]", '#' => "[#]", _ => c.ToString() }));
    private static List<XElement> Identity(Guid id, string name, string nick) =>
        [Item("InstanceGuid", id), Item("Name", name), Item("NickName", nick), Item("Description", "")];
    private static XElement Attributes(GhNodeBounds b, bool corner) => Chunk("Attributes",
        [Typed("Bounds", "drawing_rectanglef", 35, new XElement[] { new("X", b.X), new("Y", b.Y), new("W", b.Width), new("H", b.Height) }),
         Typed("Pivot", "drawing_pointf", 31, Point(corner ? b.X : b.X + b.Width / 2, corner ? b.Y : b.Y + b.Height / 2))]);
    private static XElement[] Point(double x, double y) => [new("X", x), new("Y", y)];
    private static XElement Colour(string name, string argb) => Typed(name, "drawing_color", 36, new XElement("ARGB", argb));
    private static XElement Version(string name, int major, int minor, int revision) => Typed(name, "version", 80,
        new XElement[] { new("Major", major), new("Minor", minor), new("Revision", revision) });
    private static XElement Chunk(string name, IEnumerable<XElement> items, IEnumerable<XElement>? children = null, int? index = null) =>
        new("chunk", new XAttribute("name", name), index.HasValue ? new XAttribute("index", index) : null,
            Table("items", items), Table("chunks", children ?? []));
    private static XElement? Table(string name, IEnumerable<XElement> entries)
    {
        var array = entries.ToArray();
        return array.Length == 0 ? null : new XElement(name, new XAttribute("count", array.Length), array);
    }
    private static XElement Item(string name, object value, int? index = null) => value switch
    {
        string s => Typed(name, "string", 10, s, index),
        int i => Typed(name, "int32", 3, i, index),
        Guid id => Typed(name, "guid", 9, id.ToString("D"), index),
        bool b => Typed(name, "bool", 1, b, index),
        double d => Typed(name, "double", 6, d.ToString("R", CultureInfo.InvariantCulture), index),
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
    private static XElement Typed(string name, string type, int code, object data, int? index = null) =>
        new("item", new XAttribute("name", name), new XAttribute("type_name", "gh_" + type), new XAttribute("type_code", code),
            index.HasValue ? new XAttribute("index", index) : null,
            data is string { Length: > 0 } s && string.IsNullOrWhiteSpace(s) ? new XAttribute(XNamespace.Xml + "space", "preserve") : null, data);
}
