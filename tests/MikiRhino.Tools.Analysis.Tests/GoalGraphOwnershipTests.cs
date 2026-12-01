using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Tests;

public sealed class GoalGraphOwnershipTests
{
    private static readonly Guid DefinitionId = new("acdccdd0-a940-4098-9ab1-64852027bad2");
    private static readonly string Runtime = "7384";

    private static GoalSeekRequest Request(string target, string? serial) =>
        new(target, [new("width", 1, 10, 1)], [new("height", MaxValue: 30)], RhinoDocumentSerial: serial);

    private static GoalGraphOwnership.Source BindTarget(GoalGraphOwnership bindings, object document, string target,
        string runtime, Guid id, uint serial, uint? owner, string? explicitSerial, string? slug, string locale)
    {
        bindings.CaptureAndBind(document, Request(target, explicitSerial), runtime, id, serial, () => owner, slug, locale, () => true);
        return bindings.For(document)!;
    }

    [Fact]
    public void InvalidFirstRequestAndFailedReadbackLeaveGraphUnclaimed()
    {
        var graph = new object();
        var bindings = new GoalGraphOwnership();
        var first = Request(Runtime, "1");
        var reads = 0;
        string Capture() { reads++; return "graph-and-revision"; }
        string Pair(GoalSeekRequest request, uint serial, Func<string> capture) =>
            bindings.CaptureAndBind(graph, request, Runtime, DefinitionId, serial, () => null, null, "en", capture);

        var invalid = first with { Parameters = [new("width", 5, 5, 1)] };
        Assert.Throws<InvalidOperationException>(() => Pair(invalid, 1, Capture));
        Assert.Equal(0, reads);
        Assert.Null(bindings.For(graph));
        Assert.Throws<IOException>(() => Pair(first, 1, () => throw new IOException("revision capture failed")));
        Assert.Null(bindings.For(graph));
        Assert.Equal("graph-and-revision", Pair(Request(Runtime, "2"), 2, Capture));
        Assert.Equal(1, reads);
        Assert.Equal(2u, bindings.For(graph)!.RhinoSerial);
    }

    [Fact]
    public void ForeignOutgoingCanvasCanBeReplacedWithANewGraphButCannotBeEvaluated()
    {
        var bindings = new GoalGraphOwnership();
        var outgoing = new object();
        var created = new object();
        BindTarget(bindings, outgoing, Runtime, Runtime, DefinitionId, 1, null, "1", null, "en");

        GoalGraphOwnership.RequireActiveCanvas(outgoing, outgoing, Runtime, Runtime, "en");
        var current = BindTarget(bindings, created, "7391", "7391", Guid.NewGuid(), 2, 2, null, null, "en");
        Assert.Equal(2u, current.RhinoSerial);
        Assert.Equal(1u, bindings.For(outgoing)!.RhinoSerial);
        Assert.Throws<InvalidOperationException>(() => BindTarget(bindings, outgoing, Runtime, Runtime, DefinitionId, 2, null, "2", null, "en"));
        Assert.Throws<InvalidOperationException>(() => GoalGraphOwnership.RequireActiveCanvas(outgoing, created, Runtime, Runtime, "en"));
        Assert.Throws<InvalidOperationException>(() => GoalGraphOwnership.RequireActiveCanvas(outgoing, outgoing, Runtime, "7391", "en"));
    }

    [Theory]
    [InlineData("7384")]
    [InlineData("acdccdd0-a940-4098-9ab1-64852027bad2")]
    [InlineData("verified-skill")]
    public void ExplicitIdsAndVerifiedSlugCannotOverrideAnotherRhinoDocumentOwner(string target)
    {
        var bindings = new GoalGraphOwnership();
        var graph = new object();
        var slug = target == "verified-skill" ? target : null;
        var error = Assert.Throws<InvalidOperationException>(() =>
            BindTarget(bindings, graph, target, Runtime, DefinitionId, 2, 1, "2", slug, "en"));
        Assert.Equal("gh.documentChanged", error.Data["i18nKey"]);
        Assert.Null(bindings.For(graph));
        var source = BindTarget(bindings, graph, target, Runtime, DefinitionId, 1, 1, null, slug, "en");
        Assert.Throws<InvalidOperationException>(() => source.Require(Runtime, DefinitionId, 2, 2, "en"));
        Assert.Throws<InvalidOperationException>(() => source.Require(Runtime, DefinitionId, 1, 2, "en"));
        Assert.Throws<InvalidOperationException>(() => source.Require(Runtime, DefinitionId, 1, null, "en"));
        source.Require(Runtime, DefinitionId, 1, 1, "en");
    }

    [Theory]
    [InlineData("7384")]
    [InlineData("acdccdd0-a940-4098-9ab1-64852027bad2")]
    public void UnmanagedDefinitionNeedsAnExplicitPairWhichSurvivesDocumentSwitches(string target)
    {
        var bindings = new GoalGraphOwnership();
        var graph = new object();
        GoalGraphOwnership.Source Bind(uint serial, string? explicitSerial) =>
            BindTarget(bindings, graph, target, Runtime, DefinitionId, serial, null, explicitSerial, null, "en");
        var error = Assert.Throws<InvalidOperationException>(() => Bind(1, null));
        Assert.Equal("analysis.goalBinding", error.Data["i18nKey"]);
        Assert.Throws<InvalidOperationException>(() => Bind(1, "2"));
        var source = Bind(1, "1");
        Assert.Same(source, Bind(1, null));
        Assert.Throws<InvalidOperationException>(() => Bind(2, "2"));
        Assert.Throws<InvalidOperationException>(() => source.Require("reopened", DefinitionId, 1, null, "en"));
        Assert.Throws<InvalidOperationException>(() => source.Require(Runtime, Guid.NewGuid(), 1, null, "en"));
        Assert.Throws<InvalidOperationException>(() => source.Require(Runtime, DefinitionId, 2, null, "en"));
        Assert.Null(bindings.For(new object()));
        Assert.Throws<InvalidOperationException>(() => BindTarget(bindings, new object(), "wrong", Runtime, DefinitionId, 2, null, "2", null, "en"));
        BindTarget(bindings, new object(), "7391", "7391", DefinitionId, 2, null, "2", null, "en");
    }
}
