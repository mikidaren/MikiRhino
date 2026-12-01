using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhGraphIrAndLayoutTests
{
    private const string Inputs = "01_inputs", Form = "02_massing", Output = "05_output";
    private static GhRecipeNode Panel(string id, string stage = Inputs) => new(id, "Panel", stage, id, PanelText: id);
    private static GhRecipeNode Slider(string id) => new(id, "NumberSlider", Inputs, id, Slider: new(-10, 20, 1.25, 2, "m"));
    private static GhRecipeWire Connect(string a, string b, GhTreeModifier tree = GhTreeModifier.None) => new(a, "Text", b, "Text", tree);
    private static GhGraphRecipe Graph(params GhRecipeNode[] nodes) => new("1.0", "Arch & form", "Architect's <study>", nodes, []);
    private static GhRecipeValidationResult Check(GhGraphRecipe r) => new GhRecipeValidator().Validate(r);
    private static string Encode(GhGraphRecipe r) => new GhGraphCompiler().CompileToGhx(r, new GhAutoLayoutEngine().Layout(r));

    [Fact]
    public void RejectsInvalidIdentityVersionStagePortsCyclesAndUnknownNodes()
    {
        var good = Graph(Panel("a"), Panel("b", Form));
        var cases = new (GhGraphRecipe Recipe, string Error)[]
        {
            (good with { RecipeVersion = "2.0" }, "gh.recipe.version"),
            (good with { Nodes = [] }, "gh.recipe.count"),
            (Graph(Panel("a"), Panel("a")), "gh.recipe.id"),
            (Graph(Panel("a\n")), "gh.recipe.id"),
            (Graph(Panel("a", "no-stage")), "gh.recipe.stage"),
            (Graph(Panel("a") with { Component = Guid.NewGuid().ToString() }), "gh.recipe.component"),
            (good with { Wires = [Connect("a", "absent")] }, "gh.recipe.endpoint"),
            (good with { Wires = [Connect("a", "b") with { ToInput = "NoPort" }] }, "gh.recipe.port"),
            (good with { Wires = [Connect("b", "a")] }, "gh.recipe.stageOrder"),
            (good with { Wires = [Connect("a", "a")] }, "gh.recipe.cycle"),
            (good with { Wires = [Connect("a", "b"), Connect("a", "b")] }, "gh.recipe.duplicateWire"),
            (good with { Stages = [new("s", "A", "#bad"), new("s", "B", "#000000")] }, "gh.recipe.stage"),
            (good with { BakeTargets = [new("a", "Missing", "Bake")] }, "gh.recipe.bake"),
            (Graph(Panel("a") with { ScriptCode = "x=1" }), "gh.recipe.options"),
            (Graph(Panel("a") with { PanelText = "\u0001" }), "gh.recipe.text")
        };
        foreach (var (recipe, error) in cases)
        {
            var result = Check(recipe);
            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, i => i.Code == error);
            Assert.Throws<InvalidOperationException>(() => new GhAutoLayoutEngine().Layout(recipe));
        }
    }

    [Theory]
    [InlineData(3, 2, 2, 1)]
    [InlineData(2, 2, 2, 1)]
    [InlineData(0, 2, -0.1, 1)]
    [InlineData(0, 2, 3, 1)]
    [InlineData(0, 2, 1, -1)]
    [InlineData(0, 2, 1, 7)]
    [InlineData(0, 2, 1.25, 1)]
    [InlineData(double.NaN, 2, 1, 1)]
    [InlineData(0, double.PositiveInfinity, 1, 1)]
    [InlineData(0, double.MaxValue, 1, 1)]
    public void RejectsSliderDomainsTheNativeDecimalControlCannotRepresent(double min, double max, double value, int decimals)
    {
        var result = Check(Graph(Slider("s") with { Slider = new(min, max, value, decimals) }));
        Assert.Contains(result.Errors, i => i.Code == "gh.recipe.slider");
    }

    [Fact]
    public void FanInReportsListBranchAmbiguityAndRejectsConflictingInputMappings()
    {
        var recipe = Graph(new("a", "Series", Inputs, "A"), new("b", "Series", Inputs, "B"),
            new("m", "Merge", Form, "Merge"), Slider("unused")) with
        {
            Wires = [new("a", "Series", "m", "Data 1"), new("b", "Series", "m", "Data 2")]
        };
        var result = Check(recipe);
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, i => i.Code == "gh.recipe.treeMismatch" && i.NodeId == "m");
        Assert.Contains(result.Warnings, i => i.Code == "gh.recipe.unused" && i.NodeId == "unused");
        var wires = recipe.Wires.ToArray();
        wires[1] = wires[1] with { TreeModifier = GhTreeModifier.Graft };
        Assert.DoesNotContain(Check(recipe with { Wires = wires }).Warnings, i => i.Code == "gh.recipe.treeMismatch");
        wires[1] = wires[1] with { ToInput = "Data 1" };
        Assert.Contains(Check(recipe with { Wires = wires }).Errors, i => i.Code == "gh.recipe.modifier");
    }

    [Fact]
    public void LayoutIsDeterministicLeftToRightAndEnclosesEveryNodeAtTheCaps()
    {
        var stages = GhRecipeStage.Canonical;
        var nodes = Enumerable.Range(0, 200).Select(i => Panel($"n{i:D3}", stages[i / 40].Id)).ToArray();
        var wires = Enumerable.Range(2, 198).SelectMany(i => new[] {
            Connect(nodes[i-1].Id, nodes[i].Id), Connect(nodes[i-2].Id, nodes[i].Id) }).ToList();
        wires.AddRange(Enumerable.Range(3, 4).Select(i => Connect(nodes[i-3].Id, nodes[i].Id)));
        var recipe = Graph(nodes) with { Wires = wires };
        Assert.Equal(400, wires.Count);
        Assert.True(Check(recipe).IsValid);
        Assert.Contains(Check(recipe with { Nodes = [..nodes, Panel("extra")] }).Errors, i => i.Code == "gh.recipe.count");
        Assert.Contains(Check(recipe with { Wires = [..wires, Connect(nodes[0].Id, nodes[^1].Id)] }).Errors, i => i.Code == "gh.recipe.count");
        var engine = new GhAutoLayoutEngine();
        var layout = engine.Layout(recipe);
        var reversed = engine.Layout(recipe with { Nodes = nodes.Reverse().ToArray(), Wires = wires.AsEnumerable().Reverse().ToArray() });
        Assert.Equal(JsonSerializer.Serialize(layout), JsonSerializer.Serialize(reversed));
        VerifyLayout(recipe, layout);
        Assert.Equal(5, layout.Groups.Count);
        Assert.Equal(200, new GhxGraphParser().Parse(Encode(recipe)).Components.Count);
    }

    [Fact]
    public void BarycenterSweepOrdersCrossedColumnsByTheirNeighbors()
    {
        var nodes = Enumerable.Range(0, 20).Select(i => Panel($"n{i:D2}", GhRecipeStage.Canonical[i / 4].Id)).ToArray();
        var wires = Enumerable.Range(4, 16).Select(i => Connect(nodes[4 * (i / 4 - 1) + 3 - i % 4].Id, nodes[i].Id)).ToArray();
        var recipe = Graph(nodes) with { Wires = wires };
        var layout = new GhAutoLayoutEngine().Layout(recipe);
        VerifyLayout(recipe, layout);
        foreach (var wire in wires)
            Assert.Equal(layout.Nodes[wire.FromNodeId].Y, layout.Nodes[wire.ToNodeId].Y);
    }

    private static void VerifyLayout(GhGraphRecipe recipe, GhLayoutPlan layout)
    {
        var boxes = layout.Nodes.Values.ToArray();
        for (var i = 0; i < boxes.Length; i++)
            foreach (var b in boxes.Skip(i+1))
                Assert.True(boxes[i].X + boxes[i].Width <= b.X || b.X + b.Width <= boxes[i].X ||
                    boxes[i].Y + boxes[i].Height <= b.Y || b.Y + b.Height <= boxes[i].Y);
        foreach (var w in recipe.Wires)
            Assert.True(layout.Nodes[w.FromNodeId].X + layout.Nodes[w.FromNodeId].Width < layout.Nodes[w.ToNodeId].X);
        foreach (var g in layout.Groups)
        {
            Assert.Equal(recipe.EffectiveStages.Single(s => s.Id == g.StageId).ColorHex, g.ColorHex);
            foreach (var n in g.NodeIds.Select(id => layout.Nodes[id]))
                Assert.True(g.Bounds.X < n.X && g.Bounds.Y < n.Y && g.Bounds.X + g.Bounds.Width > n.X+n.Width &&
                    g.Bounds.Y + g.Bounds.Height > n.Y+n.Height);
        }
    }

    [Fact]
    public void ExportRoundTripsNativeItemsBindingsGroupsModifiersAndNamedPorts()
    {
        var input = Slider("s") with { NickName = "<X & Y>" };
        var script = new GhRecipeNode("script", "Python3Script", Form, "Python", ScriptCode: "a = '<door & window>'");
        var id = Guid.NewGuid().ToString();
        var recipe = Graph(input, new("pt", "ConstructPoint", Form, "P"), script,
            new("crv", "CurveParam", Inputs, "Curve", RhinoBinding: new(GhBindingKind.ObjectIds, ObjectIds: [id])),
            new("pipe", "GeometryPipeline", Inputs, "Layer", RhinoBinding: new(GhBindingKind.LayerName, "Wing::*A?")),
            new("items", "ListItem", Form, "Item"), Panel("out", Output) with { PanelText = "<&>\r\n立面" }) with
        {
            Wires = [new("s", "Value", "pt", "X coordinate", GhTreeModifier.Flatten),
                new("pt", "Point", "script", "x", GhTreeModifier.Simplify), new("script", "a", "items", "List", GhTreeModifier.Graft),
                new("items", "Item", "out", "Text")]
        };
        var layout = new GhAutoLayoutEngine().Layout(recipe);
        var compiler = new GhGraphCompiler();
        var plan = compiler.CompileToLivePlan(recipe, layout);
        var xml = compiler.CompileToGhx(recipe, layout);
        Assert.Equal(xml, Encode(recipe));
        Assert.Contains("&lt;X &amp; Y&gt;", xml);
        var doc = XDocument.Parse(xml);
        var items = doc.Descendants("item").ToLookup(e => (string?)e.Attribute("name"), e => e.Value);
        Assert.Contains("1", items["Mapping"]);
        Assert.Contains("2", items["Mapping"]);
        Assert.Contains("true", items["SimplifyData"]);
        Assert.Contains(id, items["RefID"]);
        Assert.Contains("-1", items["EdgeIndex"]);
        Assert.Contains("Wing::[*]A[?]", items["LayerFilter"]);
        Assert.Contains("true", items["SublayerFiltering"]);
        Assert.Equal("1073741885", Assert.Single(items["TypeFilter"]));
        Assert.Equal(layout.Groups.Count, items["GUID"].Count(i => i == GhComponentCatalog.GroupType.ToString()));
        Assert.Contains("1c282eeb-dd16-439f-94e4-7d92b542fe8b", items["TypeHintID"]);
        var code = Encoding.UTF8.GetString(Convert.FromBase64String(Assert.Single(items["Text"])));
        Assert.Contains("__rhino_doc__ = None", code);
        Assert.DoesNotContain("RhinoDocument", code);
        Assert.Contains(script.ScriptCode!, code);
        Assert.Contains("0", items["number"]);
        var graph = new GhxGraphParser().Parse(xml);
        Assert.Equal(recipe.Nodes.Count, graph.Components.Count);
        Assert.Equal(recipe.Wires.Count, graph.Wires.Count);
        Assert.Empty(graph.Diagnostics);
        Assert.All(graph.Wires, w => Assert.NotNull(w.SourceComponentGuid));
        Assert.Equal(Enum.GetValues<GhTreeModifier>().Order(), graph.Wires.Select(w => w.TreeModifier).Order());
        var pt = graph.Components.Single(c => c.NickName == "P");
        Assert.Equal(Form, pt.StageId);
        Assert.Equal("Massing / Form", pt.StageTitle);
        Assert.Equal(layout.Nodes["pt"].X, pt.X);
        Assert.Equal(layout.Nodes["pt"].Y, pt.Y);
        Assert.Equal(["s"], pt.UpstreamNodeIds);
        var slider = graph.Parameters.Single(p => p.Kind == GhParameterKind.Slider);
        Assert.Equal(-10m, slider.Min); Assert.Equal(20m, slider.Max); Assert.Equal(2, slider.Decimals);
        Assert.Equal(1.25m, slider.CurrentValue.GetDecimal());
        Assert.Contains(graph.Components, c => c.NickName == "<X & Y>");
        Assert.Equal("<&>\r\n立面", graph.Parameters.Single(p => p.Kind == GhParameterKind.Panel).CurrentValue.GetString());
        Assert.Equal(plan.DocumentId, graph.DocumentId);
        Assert.Equal(JsonSerializer.Serialize(recipe), JsonSerializer.Serialize(compiler.ReadRecipe(xml)));
        var changed = xml.Replace("name=\"Value\" type_name=\"gh_double\" type_code=\"6\">1.25", "name=\"Value\" type_name=\"gh_double\" type_code=\"6\">1.50", StringComparison.Ordinal);
        Assert.NotEqual(xml, changed);
        Assert.Equal("gh.graphUnmanaged", Assert.Throws<InvalidOperationException>(() => compiler.ReadRecipe(changed)).Data["i18nKey"]);
        Assert.Throws<InvalidOperationException>(() => compiler.ReadRecipe("<!DOCTYPE Archive SYSTEM 'file:///local'><Archive/>"));
    }

    [Fact]
    public void RejectsMalformedLayoutAndPreservesStableIdsAcrossPatches()
    {
        var r = Graph(Panel("a"), Panel("b", Form)) with { Wires = [Connect("a", "b")] };
        var c = new GhGraphCompiler();
        var layout = new GhAutoLayoutEngine().Layout(r);
        var bad = new Dictionary<string, GhNodeBounds>(layout.Nodes) { ["b"] = layout.Nodes["a"] };
        Assert.Throws<InvalidOperationException>(() => c.CompileToLivePlan(r, layout with { Nodes = bad }));
        bad["b"] = layout.Nodes["b"] with { Y = double.NaN };
        Assert.Throws<InvalidOperationException>(() => c.CompileToGhx(r, layout with { Nodes = bad }));
        Assert.Throws<InvalidOperationException>(() => c.CompileToGhx(r, layout with { Groups = [] }));
        var r2 = new GhPatchPlan([new("addNode", Node: Panel("z"))]).Apply(r);
        Assert.Equal(c.CompileToLivePlan(r, layout).Nodes[0].InstanceGuid, c.CompileToLivePlan(r2, new GhAutoLayoutEngine().Layout(r2)).Nodes[0].InstanceGuid);
    }

    [Fact]
    public void PatchesAreAtomicStrictAndCoverAllSevenOperations()
    {
        var recipe = Graph(Slider("s"), new("py", "Python3Script", Form, "Python"), Panel("out", Output)) with
        {
            Wires = [new("s", "Value", "py", "x")], BakeTargets = [new("out", "Text", "Labels")]
        };
        var w = new GhRecipeWire("py", "a", "out", "Text");
        var patch = new GhPatchPlan([new("updateSliderDomain", NodeId: "s", Slider: new(0, 6, 2, 0)),
            new("updateScript", NodeId: "py", ScriptCode: "a=x"), new("addNode", Node: Panel("extra", Output)),
            new("addWire", Wire: w), new("setTreeModifier", Wire: w with { TreeModifier = GhTreeModifier.Graft })]);
        var updated = patch.Apply(recipe);
        Assert.Equal(2, updated.Wires.Count);
        Assert.Equal(GhTreeModifier.Graft, updated.Wires[^1].TreeModifier);
        Assert.Equal("a=x", updated.Nodes.Single(n => n.Id == "py").ScriptCode);
        Assert.Equal(0, updated.Nodes.Single(n => n.Id == "s").Slider!.Decimals);
        var removed = new GhPatchPlan([new("removeWire", Wire: w), new("removeNode", NodeId: "out")]).Apply(updated);
        Assert.Single(removed.Wires);
        Assert.Empty(removed.BakeTargets!);
        Assert.Throws<InvalidOperationException>(() => new GhPatchPlan([new("removeNode", NodeId: "s"), new("removeWire", Wire: w)]).Apply(recipe));
        Assert.Throws<InvalidOperationException>(() => new GhPatchPlan([new("addWire", NodeId: "py", Wire: w)]).Apply(recipe));
        Assert.Equal(3, recipe.Nodes.Count);
        Assert.Single(recipe.Wires);
        Assert.Null(recipe.Nodes[1].ScriptCode);
    }

    [Theory]
    [InlineData("""{"id":"accepted","id":"replacement","component":"Panel","stageId":"01_inputs","nickName":"Panel"}""")]
    [InlineData("""{"id":"py","component":"Python3Script","stageId":"01_inputs","nickName":"Script","scriptCode":"a=1","scriptCode":"a=2"}""")]
    [InlineData("""{"id":"s","component":"NumberSlider","stageId":"01_inputs","nickName":"A","slider":{"min":0,"max":4,"value":1,"value":3}}""")]
    public void StrictReaderRejectsAmbiguousNestedOperations(string node)
    {
        using var json = JsonDocument.Parse("""[{"op":"addNode","node":""" + node + "}]");
        Assert.Throws<JsonException>(() => GhRecipeJson.Read<GhPatchOperation[]>(json.RootElement));
    }

    [Fact]
    public void StrictReaderChecksArrayLimitsBeforeMaterializingRecords()
    {
        var op = new GhPatchOperation("removeNode", NodeId: "a");
        var recipe = Graph(Enumerable.Range(0, 200).Select(i => Panel($"n{i}")).ToArray());
        Assert.Equal(200, GhRecipeJson.Read<GhGraphRecipe>(JsonSerializer.SerializeToElement(recipe, GhRecipeJson.Options)).Nodes.Count);
        Assert.Throws<JsonException>(() => GhRecipeJson.Read<GhGraphRecipe>(JsonSerializer.SerializeToElement(
            recipe with { Nodes = [.. recipe.Nodes, Panel("extra")] }, GhRecipeJson.Options)));
        Assert.Throws<JsonException>(() => GhRecipeJson.Read<GhPatchOperation[]>(JsonSerializer.SerializeToElement(
            Enumerable.Repeat(op, 401), GhRecipeJson.Options)));
        var archive = XDocument.Parse(Encode(Graph(Panel("a"))));
        var recipeItem = archive.Descendants("item").Single(item => (string?)item.Attribute("name") == "Recipe");
        recipeItem.Value = recipeItem.Value.Replace("\"id\":\"a\"", "\"id\":\"b\",\"id\":\"a\"", StringComparison.Ordinal);
        Assert.Equal("gh.graphUnmanaged", Assert.Throws<InvalidOperationException>(
            () => new GhGraphCompiler().ReadRecipe(archive.ToString())).Data["i18nKey"]);
    }

    [Fact]
    public void ToolSchemasExposeRealPortNamesRequiredFieldsAndOperationDiscriminators()
    {
        var tools = GrasshopperToolDefinitions.ForLocale().ToDictionary(d => d.Name);
        var build = tools["gh_build_graph"];
        var patch = tools["gh_patch_graph"];
        Assert.All(new[] {build, patch, tools["gh_bake_outputs"]}, t => Assert.True(t.Destructive));
        var r = Graph(Panel("a"));
        Assert.True(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new { recipe = r }, GhRecipeJson.Options), build.Parameters));
        Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new { recipe = new { nodes = new[] { 1 } } }), build.Parameters));
        var schema = build.Parameters.GetProperty("properties").GetProperty("recipe").GetProperty("properties");
        Assert.Equal(200, schema.GetProperty("nodes").GetProperty("maxItems").GetInt32());
        Assert.Contains("X coordinate", schema.GetProperty("nodes").GetProperty("items").GetProperty("properties")
            .GetProperty("component").GetProperty("description").GetString());
        var operation = patch.Parameters.GetProperty("properties").GetProperty("operations").GetProperty("items");
        Assert.Equal(7, operation.GetProperty("oneOf").GetArrayLength());
        Assert.Equal(2, patch.Parameters.GetProperty("oneOf").GetArrayLength());
        var args = JsonSerializer.SerializeToElement(new { ghDocumentId = "123", operations = new[] { new GhPatchOperation("addNode", Node: Panel("b")) } }, GhRecipeJson.Options);
        Assert.True(ToolArgumentValidator.IsValid(args, patch.Parameters));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<GhSliderSpec>("""{"min":0,"max":2}""", GhRecipeJson.Options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<GhRecipeNode>("""{"id":"n","typeGuid":"untrusted"}""", GhRecipeJson.Options));
    }

    [Fact]
    public void Python3ScriptCompilerDisablesMarshGuidsSoGeometryInputsStayNative()
    {
        var recipe = Graph(new GhRecipeNode("py", "Python3Script", Form, "Script", ScriptCode: "a = x"));
        var archive = XDocument.Parse(Encode(recipe));
        var py = archive.Descendants("chunk").First(chunk => (string?)chunk.Attribute("name") == "Object" &&
            chunk.Descendants("item").Any(item => (string?)item.Attribute("name") == "GUID" && item.Value == "719467e6-7cf5-4848-99b0-c5dd57e5442c"));
        var marshGuids = py.Descendants("item").Single(item => (string?)item.Attribute("name") == "MarshGuids");
        Assert.Equal("false", marshGuids.Value);
    }
}
