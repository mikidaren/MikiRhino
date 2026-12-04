using System.Drawing;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    private ToolCallResult BakeOutputs(JsonElement args, CancellationToken token)
    {
        RequireFields(args, ["ghDocumentId"], ["nodeTargets", "targetLayer"]);
        var doc = host.BoundDocument();
        var document = ActiveDocument();
        var runtime = Text(args, "ghDocumentId", 20);
        RequireIdentity(document, runtime);
        RequireIdle(document);
        var state = Managed(document);
        var plan = state.Plan;
        if (GraphRevision(document) != state.Revision) throw Error("gh.documentChanged");
        var overrideLayer = args.TryGetProperty("targetLayer", out _) ? Text(args, "targetLayer", 256) : null;
        var selection = new HashSet<string>(StringComparer.Ordinal);
        if (args.TryGetProperty("nodeTargets", out var ids))
        {
            if (ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() is < 1 or > 200) throw Error("gh.invalidArguments");
            foreach (var id in ids.EnumerateArray())
            {
                if (id.ValueKind != JsonValueKind.String) throw Error("gh.invalidArguments");
                var value = id.GetString();
                var match = plan.Nodes.FirstOrDefault(n => n.Node.Id == value) ??
                    (Guid.TryParse(value, out var guid) ? plan.Nodes.FirstOrDefault(n => n.InstanceGuid == guid) : null);
                if (match is null || !selection.Add(match.Node.Id)) throw Error("gh.invalidArguments");
            }
        }
        var targets = plan.Recipe.BakeTargets ?? [];
        if (targets.Count > 0 && selection.Any(id => !targets.Any(target => target.NodeId == id))) throw Error("gh.invalidArguments");
        if (targets.Count == 0)
        {
            // With no recipe targets, use the selected nodes or terminal geometric outputs.
            var sources = plan.Wires.Select(w => w.Wire.FromNodeId).ToHashSet(StringComparer.Ordinal);
            targets = plan.Nodes.Where(n => selection.Count > 0 ? selection.Contains(n.Node.Id) : !sources.Contains(n.Node.Id))
                .SelectMany(n => GhComponentCatalog.Standard.Components[n.Node.Component].Outputs.Where(p =>
                    p.ValueType is "Point" or "Curve" or "Circle" or "Line" or "Rectangle" or "Surface" or "Brep" or "Geometry" or "Mesh" or "Data" or "Extrusion" or "Box")
                    .Select(p => new GhBakeTarget(n.Node.Id, p.PortName, "Grasshopper", null))).ToArray();
        }
        var selected = targets.Where(t => selection.Count == 0 || selection.Contains(t.NodeId)).ToArray();
        if (selected.Length == 0 || selection.Any(id => !selected.Any(t => t.NodeId == id))) throw Error("gh.bakeEmpty");
        var builder = Builder() ?? throw Error("gh.liveUnavailable");
        var contractRecipe = plan.Recipe.Contracts is { Count: > 0 } ? CurrentRecipe(document, state) : null;
        var prepared = new List<(string NodeId, GeometryBase Geometry, string Layer, Color? Color)>();
        var contractScope = selected.Length == targets.Count ? "all" : "selected";
        try
        {
            foreach (var target in selected)
            {
                var live = plan.Nodes.Single(n => n.Node.Id == target.NodeId);
                var component = FindObject(document, live.InstanceGuid);
                var ports = GhComponentCatalog.Standard.Components[live.Node.Component].Outputs;
                var index = ports.Select(p => p.PortName).ToList().IndexOf(target.OutputName);
                var output = builder.Port(component, false, index);
                if (GetOptional(component, "Phase")?.ToString() != "Computed" || GetOptional(component, "Locked") is true)
                    throw Error("gh.solveFailed");
                var data = Get<object>(output, "VolatileData");
                var count = prepared.Count;
                foreach (var goo in Enumerate(Call(data, "AllData", true)))
                {
                    token.ThrowIfCancellationRequested();
                    if (prepared.Count >= 4096) throw Error("gh.graphTooLarge");
                    var shape = Call(goo, "ScriptVariable") switch
                    {
                        GeometryBase g => g.Duplicate(), Point3d p => new Rhino.Geometry.Point(p),
                        Line l => new LineCurve(l), Arc a => new ArcCurve(a), Circle c => new ArcCurve(c),
                        Box b => b.ToBrep(), Rectangle3d r => r.ToNurbsCurve(), Polyline p => new PolylineCurve(p),
                        Sphere s => s.ToBrep(), _ => throw Error("gh.bakeEmpty")
                    };
                    if (shape is null || !shape.IsValid) { shape?.Dispose(); throw Error("gh.readbackFailed"); }
                    prepared.Add((target.NodeId, shape, overrideLayer ?? target.LayerName, target.DisplayColorHex is { } hex ? ColorTranslator.FromHtml(hex) : null));
                }
                if (prepared.Count == count && !target.Optional && contractRecipe is null) throw Error("gh.bakeEmpty");
            }

            token.ThrowIfCancellationRequested();
            var selectedNodes = selected.Select(t => t.NodeId).Distinct(StringComparer.Ordinal).ToArray();
            IReadOnlyList<GhContractCheck> preflight = contractRecipe is null ? [] : ContractChecks(doc, contractRecipe, selectedNodes,
                prepared.Select(p => (p.NodeId, p.Geometry)), token);
            if (preflight.Any(c => c.Status == "FAIL"))
                return Result(false, new { ghDocumentId = runtime, bakedObjectIds = Array.Empty<Guid>(), bakedCount = 0,
                    contractChecks = preflight, contractScope });
            if (prepared.Count == 0) throw Error("gh.bakeEmpty");
            var writes = new List<(string NodeId, Guid Id, int Layer, Color? Color, GeometryBase Geometry)>();
            var before = RhinoState();
            var transaction = host.BeginTransaction(GhI18n.Text("gh.transactionTitle", locale));
            return GrasshopperBatchTransaction.Execute(transaction, action => WhileDisabled(document, action, true),
                () => { RequireIdentity(document, runtime); RequireIdle(document); },
                () =>
                {
                    foreach (var (nodeId, geometry, layerPath, color) in prepared)
                    {
                        token.ThrowIfCancellationRequested();
                        RequireIdentity(document, runtime);
                        var index = BakeLayer(doc, layerPath);
                        using var attributes = new ObjectAttributes { LayerIndex = index };
                        if (color.HasValue) { attributes.ColorSource = ObjectColorSource.ColorFromObject; attributes.ObjectColor = color.Value; }
                        var id = doc.Objects.Add(geometry, attributes);
                        if (id == Guid.Empty) throw Error("gh.readbackFailed");
                        writes.Add((nodeId, id, index, color, geometry));
                    }
                },
                () => { }, // Baking consumes the existing solution. It never runs user scripts.
                () =>
                {
                    var ids = writes.Select(w => w.Id).ToArray();
                    var actual = RhinoState();
                    if (ids.Distinct().Count() != ids.Length || !actual.Keys.Except(before.Keys).ToHashSet().SetEquals(ids) ||
                        before.Any(pair => !actual.TryGetValue(pair.Key, out var now) || now != pair.Value)) throw Error("gh.readbackFailed");
                    var observed = new List<(string NodeId, GeometryBase Geometry)>();
                    foreach (var (nodeId, id, layer, color, geometry) in writes)
                    {
                        var obj = doc.Objects.FindId(id);
                        if (obj is null || obj.IsDeleted || obj.Attributes.LayerIndex != layer || !obj.Geometry.IsValid ||
                            !GeometryBase.GeometryEquals(geometry, obj.Geometry) ||
                            color.HasValue && (obj.Attributes.ColorSource != ObjectColorSource.ColorFromObject ||
                                obj.Attributes.ObjectColor.ToArgb() != color.Value.ToArgb())) throw Error("gh.readbackFailed");
                        observed.Add((nodeId, obj.Geometry));
                    }
                    IReadOnlyList<GhContractCheck> checks = contractRecipe is null ? [] : ContractChecks(doc, contractRecipe, selectedNodes, observed, token);
                    if (checks.Any(c => c.Status == "FAIL"))
                    {
                        var failure = Result(false, new { ghDocumentId = runtime, bakedObjectIds = Array.Empty<Guid>(),
                            bakedCount = 0, rolledBack = true, contractChecks = checks, contractScope });
                        return (failure, failure);
                    }
                    ToolCallResult Report(string? diagnostic) => Result(true, new { ghDocumentId = runtime, bakedObjectIds = ids,
                        bakedCount = ids.Length, finalizationDiagnostic = diagnostic, contractChecks = checks, contractScope }) with { CreatedIds = ids };
                    return (Report(null), Report("gh.finalizationFailed"));
                }, () => { }, () => { },
                () =>
                {
                    var restored = RhinoState();
                    if (before.Count != restored.Count || before.Any(p => !restored.TryGetValue(p.Key, out var value) ||
                        p.Value.Geometry != value.Geometry)) throw Error("gh.rollbackFailed");
                }, token, locale, acceptReadback: receipt => receipt.Success);
        }
        finally { foreach (var item in prepared) item.Geometry.Dispose(); }
    }

    private int BakeLayer(RhinoDoc doc, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 256) throw Error("gh.invalidArguments");
        var parent = Guid.Empty;
        var name = "";
        var index = -1;
        foreach (var segment in path.Split("::", StringSplitOptions.None))
        {
            if (!ModelComponent.IsValidComponentName(segment)) throw Error("gh.invalidArguments");
            name = name.Length == 0 ? segment : name + "::" + segment;
            index = doc.Layers.FindByFullPath(name, -1);
            if (index < 0)
            {
                using var layer = new Layer { Name = segment, ParentLayerId = parent };
                index = doc.Layers.Add(layer);
            }
            if (index < 0 || doc.Layers[index] is not { IsLocked: false, IsReference: false, IsReferenceParentLayer: false } resolved ||
                resolved.FullPath != name) throw Error("gh.readbackFailed");
            parent = resolved.Id;
        }
        return index;
    }
}
