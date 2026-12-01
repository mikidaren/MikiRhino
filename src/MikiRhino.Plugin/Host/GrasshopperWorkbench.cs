using System.Globalization;
using System.Reflection;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    internal sealed record WorkbenchSnapshot(GhGraphSnapshot Graph, string Revision, IReadOnlyList<GhRecipeStage> Stages,
        IReadOnlyList<string> BakeTargets, double? GfaM2, double? WwrPct);

    internal WorkbenchSnapshot ReadWorkbench(string? expectedRuntimeId = null)
    {
        host.BoundDocument();
        var document = ActiveDocument();
        RequireIdentity(document, expectedRuntimeId ?? RuntimeId(document)); RequireIdle(document);
        var graph = ReadGraph(document);
        var revision = ParameterRevision(document);
        var stages = GhRecipeStage.Canonical;
        string[] targets = [];
        if (ManagedGraphs.TryGetValue(document, out var state) && state.RhinoSerial == host.DocumentSerial && GraphRevision(document) == state.Revision)
        {
            stages = state.Plan.Recipe.EffectiveStages;
            var declared = state.Plan.Recipe.BakeTargets ?? [];
            var upstream = state.Plan.Wires.Select(wire => wire.Wire.FromNodeId).ToHashSet(StringComparer.Ordinal);
            targets = state.Plan.Nodes.Where(node => declared.Count > 0 ? declared.Any(target => target.NodeId == node.Node.Id) :
                    !upstream.Contains(node.Node.Id) && GhComponentCatalog.Standard.Components[node.Node.Component].Outputs.Any(port =>
                        port.ValueType is "Point" or "Curve" or "Circle" or "Line" or "Rectangle" or "Surface" or "Brep" or "Geometry" or "Mesh" or "Data" or "Extrusion" or "Box"))
                .Select(node => node.InstanceGuid.ToString("D")).ToArray();
        }
        var gfa = Metric(document, "gfam2", "gfa(m²)", "gfa(m2)");
        var wwr = Metric(document, "wwrpct", "wwr%", "wwr(%)");
        RequireIdentity(document, graph.RuntimeId!); RequireIdle(document);
        return new(graph, revision, stages, targets, gfa, wwr);
    }

    internal string ExportWorkbenchArchive(string expectedRuntimeId, string expectedRevision)
    {
        var document = ActiveDocument();
        RequireIdentity(document, expectedRuntimeId); RequireIdle(document); RequireRevision(document, expectedRevision);
        if (ManagedGraphs.TryGetValue(document, out var managed) && managed.RhinoSerial == host.DocumentSerial && GraphRevision(document) == managed.Revision)
        {
            var recipe = CurrentRecipe(document, managed);
            return new GhGraphCompiler().CompileToGhx(recipe, new GhAutoLayoutEngine().Layout(recipe));
        }
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(item => item.GetName().Name == "GH_IO") ?? throw Error("gh.unsupportedApi");
        var type = assembly.GetType("GH_IO.Serialization.GH_Archive") ?? throw Error("gh.unsupportedApi");
        var archive = Activator.CreateInstance(type) ?? throw Error("gh.unsupportedApi");
        try
        {
            if (Call(archive, "AppendObject", document, "Definition") is not true || Call(archive, "Serialize_Xml") is not string xml)
                throw Error("gh.unsupportedApi");
            _ = new GhxGraphParser().Parse(xml, locale);
            RequireIdentity(document, expectedRuntimeId); RequireRevision(document, expectedRevision);
            return xml;
        }
        finally { (archive as IDisposable)?.Dispose(); }
    }

    private double? Metric(object document, params string[] names)
    {
        var matches = Objects(document).Where(obj => GetOptional(obj, "NickName") is string name &&
            names.Contains(name.Replace(" ", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).ToLowerInvariant(), StringComparer.Ordinal)).ToArray();
        if (matches.Length != 1) return null;
        var obj = matches[0];
        var parameters = GetOptional(obj, "Params");
        var outputs = parameters is null ? [obj] : Enumerate(GetOptional(parameters, "Output")).ToArray();
        return ReadScalarMetric(outputs);
    }

    private double? ReadScalarMetric(IEnumerable<object> outputs)
    {
        var samples = new List<(string PortName, double Number)>();
        foreach (var output in outputs)
        {
            var name = GetOptional(output, "Name") as string ?? "";
            if (name.Equals("out", StringComparison.OrdinalIgnoreCase)) continue;
            var tree = GetOptional(output, "VolatileData");
            if (tree is null) continue;
            var data = Enumerate(Call(tree, "AllData", true)).Take(2).ToArray();
            if (data.Length > 1) return null;
            if (data.Length == 0) continue;
            // Read only stock scalar goo. Custom ScriptVariable implementations may have side effects.
            if (!IsType(data[0], "Grasshopper.Kernel.Types.GH_Number") && !IsType(data[0], "Grasshopper.Kernel.Types.GH_Integer") &&
                !IsType(data[0], "Grasshopper.Kernel.Types.GH_String")) continue;
            var value = GetOptional(data[0], "Value");
            if (double.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                samples.Add((name, number));
        }
        return GhWorkbenchProjection.SingleScalarMetric(samples);
    }
}
