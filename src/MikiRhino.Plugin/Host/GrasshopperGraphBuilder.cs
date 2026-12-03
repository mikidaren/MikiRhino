using System.Drawing;
using System.Reflection;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;
using Rhino;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    /// <summary>Converts a validated plan into public GH objects without a Grasshopper assembly dependency.</summary>
    private sealed class GrasshopperGraphBuilder(GrasshopperToolsAdapter api, Assembly assembly)
    {
        // GH_GeometryPipeline.Read uses this supported filter on archives without a TypeFilter.
        // Its constructor starts with zero, which CollectVolatileData_Custom treats as no geometry.
        private const ObjectType PipelineTypes = ObjectType.Point | ObjectType.Curve | ObjectType.Surface |
            ObjectType.Brep | ObjectType.Mesh | ObjectType.Extrusion;
        internal object? Canvas => Static("ActiveCanvas");
        internal object Server => Static("DocumentServer") ?? throw api.Error("gh.unsupportedApi");
        private object? Static(string name) => assembly.GetType("Grasshopper.Instances")?.GetProperty(name,
            BindingFlags.Static | BindingFlags.Public)?.GetValue(null);
        internal object NewDocument() => New("Grasshopper.Kernel.GH_Document");
        private object New(string name, params object[] args) =>
            Activator.CreateInstance(assembly.GetType(name) ?? throw api.Error("gh.unsupportedApi"), args) ?? throw api.Error("gh.unsupportedApi");

        internal object Port(object obj, bool input, int index)
        {
            var parameters = GetOptional(obj, "Params");
            if (parameters is null && index == 0) return obj;
            return parameters is null ? throw api.Error("gh.unsupportedApi") :
                Enumerate(api.Get<object>(parameters, input ? "Input" : "Output")).ElementAtOrDefault(index) ?? throw api.Error("gh.unsupportedApi");
        }

        internal void Populate(object document, GhLiveBuildPlan plan, CancellationToken token)
        {
            var server = Static("ComponentServer") ?? throw api.Error("gh.unsupportedApi");
            var objects = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var live in plan.Nodes)
            {
                token.ThrowIfCancellationRequested();
                var obj = api.Call(server, "EmitObject", live.TypeGuid) ?? throw api.Error("gh.unsupportedApi");
                if (api.Get<Guid>(obj, "ComponentGuid") != live.TypeGuid) throw api.Error("gh.unsupportedApi");
                api.Call(obj, "NewInstanceGuid", live.InstanceGuid);
                if (GetOptional(obj, "Params") is { } parameters)
                    foreach (var input in new[] { true, false })
                    {
                        var index = 0;
                        foreach (var port in Enumerate(api.Get<object>(parameters, input ? "Input" : "Output")))
                            api.Call(port, "NewInstanceGuid", GhGraphCompiler.PortId(live.InstanceGuid, input, index++));
                    }
                api.Set(obj, "NickName", live.Node.NickName);
                Configure(obj, live.Node);
                api.Call(obj, "CreateAttributes");
                var attributes = api.Get<object>(obj, "Attributes");
                api.Set(attributes, "Pivot", new PointF((float)live.Bounds.X, (float)live.Bounds.Y));
                api.Call(attributes, "PerformLayout");
                // GH component pivots can be at the centre or at the top-left, depending on their attributes.
                var rect = api.Get<RectangleF>(attributes, "Bounds");
                var pivot = api.Get<PointF>(attributes, "Pivot");
                api.Set(attributes, "Pivot", new PointF(pivot.X + (float)live.Bounds.X - rect.Left,
                    pivot.Y + (float)live.Bounds.Y - rect.Top));
                api.Call(attributes, "ExpireLayout");
                api.Call(attributes, "PerformLayout");
                Add(document, obj);
                objects.Add(live.Node.Id, obj);
            }
            FitNativeBounds(plan, objects);
            foreach (var wire in plan.Wires)
            {
                token.ThrowIfCancellationRequested();
                var target = Port(objects[wire.Wire.ToNodeId], true, wire.ToIndex);
                var source = Port(objects[wire.Wire.FromNodeId], false, wire.FromIndex);
                var mapping = api.Get<object>(target, "DataMapping");
                var modifier = wire.Wire.TreeModifier;
                api.Set(target, "DataMapping", Enum.Parse(mapping.GetType(), modifier is GhTreeModifier.Graft or GhTreeModifier.Flatten
                    ? modifier.ToString() : "None"));
                api.Set(target, "Simplify", modifier == GhTreeModifier.Simplify);
                api.Call(target, "AddSource", source);
                if (!Enumerate(GetOptional(target, "Sources")).Contains(source)) throw api.Error("gh.readbackFailed");
            }
            foreach (var stage in plan.Groups)
            {
                token.ThrowIfCancellationRequested();
                var group = New("Grasshopper.Kernel.Special.GH_Group");
                api.Call(group, "NewInstanceGuid", stage.InstanceGuid);
                api.Set(group, "NickName", stage.Title);
                api.Set(group, "Colour", Color.FromArgb(96, ColorTranslator.FromHtml(stage.ColorHex)));
                foreach (var id in stage.NodeIds) api.Call(group, "AddObject", api.Get<Guid>(objects[id], "InstanceGuid"));
                Add(document, group);
            }
        }

        private void FitNativeBounds(GhLiveBuildPlan plan, IReadOnlyDictionary<string, object> objects)
        {
            float right = float.NegativeInfinity;
            foreach (var column in plan.Nodes.GroupBy(n => n.Bounds.X).OrderBy(c => c.Key))
            {
                var x = Math.Max((float)column.Key, right + 48);
                float bottom = float.NegativeInfinity;
                foreach (var node in column.OrderBy(n => n.Bounds.Y).ThenBy(n => n.Node.Id, StringComparer.Ordinal))
                {
                    var attributes = api.Get<object>(objects[node.Node.Id], "Attributes");
                    var bounds = api.Get<RectangleF>(attributes, "Bounds");
                    var pivot = api.Get<PointF>(attributes, "Pivot");
                    var y = Math.Max((float)node.Bounds.Y, bottom + 32);
                    api.Set(attributes, "Pivot", new PointF(pivot.X + x - bounds.Left, pivot.Y + y - bounds.Top));
                    api.Call(attributes, "ExpireLayout");
                    api.Call(attributes, "PerformLayout");
                    bounds = api.Get<RectangleF>(attributes, "Bounds");
                    bottom = bounds.Bottom;
                    right = Math.Max(right, bounds.Right);
                }
            }
        }

        internal void Verify(object document, GhLiveBuildPlan plan, GhGraphSnapshot graph)
        {
            if (graph.Components.Count != plan.Nodes.Count || api.Objects(document).Length != plan.Nodes.Count + plan.Groups.Count || graph.Wires.Count != plan.Wires.Count)
                throw api.Error("gh.readbackFailed");
            var byId = plan.Nodes.ToDictionary(n => n.Node.Id, n => api.FindObject(document, n.InstanceGuid));
            var bounds = new List<RectangleF>();
            foreach (var node in plan.Nodes)
            {
                var obj = byId[node.Node.Id];
                // Document.PostProcess can also follow an aborted outer solve. Each planned active
                // object must have finished its own CollectData/ComputeData cycle before publication.
                if (api.Get<object>(obj, "Phase").ToString() != "Computed") throw api.Error("gh.solveFailed");
                if (node.Node.Component == "GeometryPipeline" && api.Get<ObjectType>(obj, "TypeFilter") != PipelineTypes)
                    throw api.Error("gh.readbackFailed");
                if (api.Get<Guid>(obj, "ComponentGuid") != node.TypeGuid || api.Get<string>(obj, "NickName") != node.Node.NickName)
                    throw api.Error("gh.readbackFailed");
                var rect = api.Get<RectangleF>(api.Get<object>(obj, "Attributes"), "Bounds");
                if (rect.IsEmpty || bounds.Any(prior => prior.IntersectsWith(rect))) throw api.Error("gh.readbackFailed");
                bounds.Add(rect);
            }
            foreach (var group in plan.Groups)
            {
                var native = api.FindObject(document, group.InstanceGuid);
                var members = Enumerate(GetOptional(native, "ObjectIDs")).OfType<Guid>().ToHashSet();
                if (api.Get<string>(native, "NickName") != group.Title ||
                    !members.SetEquals(group.NodeIds.Select(id => api.Get<Guid>(byId[id], "InstanceGuid")))) throw api.Error("gh.readbackFailed");
            }
            foreach (var wire in plan.Wires)
            {
                var source = Port(byId[wire.Wire.FromNodeId], false, wire.FromIndex);
                var target = Port(byId[wire.Wire.ToNodeId], true, wire.ToIndex);
                if (!Enumerate(GetOptional(target, "Sources")).Contains(source) ||
                    api.Get<object>(target, "DataMapping").ToString() != (wire.Wire.TreeModifier is GhTreeModifier.Flatten or GhTreeModifier.Graft
                        ? wire.Wire.TreeModifier.ToString() : "None") ||
                    api.Get<bool>(target, "Simplify") != (wire.Wire.TreeModifier == GhTreeModifier.Simplify)) throw api.Error("gh.readbackFailed");
            }
        }

        private void Add(object document, object obj)
        {
            if (api.Call(document, "AddObject", obj, false, int.MaxValue) is not true) throw api.Error("gh.readbackFailed");
        }

        private void Configure(object obj, GhRecipeNode node)
        {
            if (node.Slider is { } spec)
            {
                var slider = api.Get<object>(obj, "Slider");
                var min = (decimal)spec.Min;
                var max = (decimal)spec.Max;
                api.Set(slider, "DecimalPlaces", spec.Decimals);
                api.Set(slider, "Maximum", Math.Max(api.Get<decimal>(slider, "Maximum"), max));
                api.Set(slider, "Minimum", min);
                api.Set(slider, "Maximum", max);
                api.Call(obj, "SetSliderValue", (decimal)spec.Value);
                if (api.Get<decimal>(slider, "Value") != (decimal)spec.Value || api.Get<decimal>(slider, "Minimum") != min ||
                    api.Get<decimal>(slider, "Maximum") != max || api.Get<int>(slider, "DecimalPlaces") != spec.Decimals)
                    throw api.Error("gh.readbackFailed");
            }
            if (node.ToggleValue is bool toggle) api.Set(obj, "Value", toggle);
            if (node.Component == "Panel") api.Set(obj, "UserText", node.PanelText ?? "");
            if (node.Component == "Python3Script")
            {
                var marshGuids = obj.GetType().GetProperty("MarshGuids");
                if (marshGuids is { CanWrite: true } && marshGuids.PropertyType == typeof(bool))
                    marshGuids.SetValue(obj, false);
                var source = GrasshopperScriptSource.Open(obj, api.Locale, newPython3: true);
                var prepared = GrasshopperGraphScriptBinding.Bind(source.Prepare(node.ScriptCode ?? ""), api.RhinoSerial);
                source.WritePrepared(prepared);
                if (source.Code != prepared) throw api.Error("gh.readbackFailed");
            }
            if (node.Component == "GeometryPipeline")
            {
                api.Set(obj, "TypeFilter", PipelineTypes);
                if (node.RhinoBinding?.LayerName is string name)
                {
                    var literal = string.Concat(name.Select(c => c is '[' or '*' or '?' or '#' ? $"[{c}]" : c.ToString()));
                    api.Set(obj, "LayerFilter", literal);
                }
                return;
            }
            if (node.RhinoBinding is not { } binding) return;
            var data = api.Get<object>(obj, "PersistentData");
            api.Call(data, "Clear");
            foreach (var id in binding.ObjectIds!)
            {
                var goo = New(node.Component == "CurveParam" ? "Grasshopper.Kernel.Types.GH_Curve" : "Grasshopper.Kernel.Types.GH_Brep");
                api.Set(goo, "ReferenceID", Guid.Parse(id));
                api.Call(data, "Append", goo);
            }
        }
    }

    private string Locale => locale;
    private uint RhinoSerial => host.DocumentSerial;
    private GrasshopperGraphBuilder? Builder()
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(item => item.GetName().Name == "Grasshopper");
        return assembly is null ? null : new(this, assembly);
    }

    private GhGraphRecipe ResolveBindings(GhGraphRecipe recipe)
    {
        if (!recipe.Nodes.Any(node => node.RhinoBinding is not null)) return recipe;
        var doc = host.BoundDocument();
        return recipe with { Nodes = recipe.Nodes.Select(node =>
        {
            if (node.RhinoBinding is not { } binding) return node;
            var layer = binding.Kind == GhBindingKind.LayerName ? doc.Layers.FindByFullPath(binding.LayerName!, -1) : -1;
            if (binding.Kind == GhBindingKind.LayerName && layer < 0) throw Error("gh.bindingInvalid");
            if (node.Component == "GeometryPipeline")
                return node;
            bool Compatible(RhinoObject obj) => node.Component == "CurveParam" ? obj.Geometry is Curve : obj.Geometry is Brep;
            IEnumerable<RhinoObject> objects = binding.Kind switch
            {
                GhBindingKind.Selection => doc.Objects.GetSelectedObjects(false, false).Where(Compatible),
                GhBindingKind.LayerName => (doc.Objects.FindByLayer(doc.Layers[layer]) ?? []).Where(Compatible),
                _ => binding.ObjectIds!.Select(id => doc.Objects.FindId(Guid.Parse(id)) is { } obj && Compatible(obj)
                    ? obj : throw Error("gh.bindingInvalid"))
            };
            var ids = objects.Select(obj => obj.Id.ToString("D")).Distinct().Order(StringComparer.Ordinal).Take(257).ToArray();
            if (ids.Length is 0 or > 256) throw Error("gh.bindingInvalid");
            return node with { RhinoBinding = new(GhBindingKind.ObjectIds, ObjectIds: ids) };
        }).ToArray() };
    }
}
