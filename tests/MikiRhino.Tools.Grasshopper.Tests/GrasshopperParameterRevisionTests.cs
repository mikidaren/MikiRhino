using System.Text.Json;
using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GrasshopperParameterRevisionTests
{
    private static readonly Guid Id = Guid.Parse("917a9a59-7a46-4a33-bc91-36b439858d20");
    private static GhGraphSnapshot Graph() => new("Definition", [new(Id, Id, "Slider", "Depth")], [],
        [new(Id, "Depth", GhParameterKind.Slider, JsonSerializer.SerializeToElement(1m), 0, 10, 2)], [], Id, "12");
    private static string Revision(GhGraphSnapshot graph, string source = "a") =>
        GrasshopperParameterRevision.Create(graph, [new(Id, source)], "en");

    [Fact]
    public void ExcludesTransientRuntimeDiagnostics()
    {
        var graph = Graph();
        Assert.Equal(Revision(graph), Revision(graph with { Diagnostics = [new(Id, GhDiagnosticLevel.Warning, "transient")] }));
    }

    [Fact]
    public void IncludesValuesSchemaWiresIdentityAndSupportedScriptSources()
    {
        var graph = Graph(); var original = Revision(graph);
        Assert.NotEqual(original, Revision(graph with { Parameters = [graph.Parameters[0] with { CurrentValue = JsonSerializer.SerializeToElement(2m) }] }));
        Assert.NotEqual(original, Revision(graph with { Parameters = [graph.Parameters[0] with { Max = 12 }] }));
        Assert.NotEqual(original, Revision(graph with { Wires = [new(Id, Id, Id, Id)] }));
        Assert.NotEqual(original, Revision(graph with { RuntimeId = "13" }));
        Assert.NotEqual(original, Revision(graph, "changed source"));
    }

    [Theory]
    [InlineData("expression:x*2", "expression:x*3")]
    [InlineData("mapping:none", "mapping:flatten")]
    [InlineData("reverse:false", "reverse:true")]
    [InlineData("simplify:false", "simplify:true")]
    [InlineData("persistent-point:0,0,0", "persistent-point:1,0,0")]
    public void IncludesPersistentSerializationWhenTheProjectedGraphAndScriptsAreUnchanged(string before, string after)
    {
        var graph = Graph();
        var original = GrasshopperParameterRevision.Create(graph, [new(Id, "same script")], "en", [new(Id, before)]);
        var changed = GrasshopperParameterRevision.Create(graph, [new(Id, "same script")], "en", [new(Id, after)]);
        Assert.NotEqual(original, changed);
    }
}
