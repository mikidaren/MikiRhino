using System.Text;
using System.Text.Json;
using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhCanvasTidyAndExplainTests
{
    private static GhGraphSnapshot Messy()
    {
        var source = GhTestData.Graph();
        var control = source.Parameters.First(p => p.Kind == GhParameterKind.Slider);
        var rotate = source.Components.First(n => !source.Parameters.Any(p => p.InstanceGuid == n.InstanceGuid));
        return source with
        {
            Components = source.Components.Select(c => c with { StageId = null, X = 0, Y = 0,
                NickName = c.InstanceGuid == control.InstanceGuid ? "Number Slider" : c.NickName,
                TypeGuid = c.InstanceGuid == rotate.InstanceGuid ? GhComponentCatalog.Standard.Components["Rotate"].TypeGuid : c.TypeGuid }).Reverse().ToArray(),
            Wires = [new(control.InstanceGuid, Guid.NewGuid(), control.InstanceGuid, rotate.InstanceGuid, TargetPortName: "Angle")]
        };
    }
    [Fact]
    public void DeterministicFiveStagesKeepIdentityAndUseTargetPortForRenames()
    {
        var graph = Messy(); var engine = new GhCanvasTidyEngine();
        var plan = engine.Plan(graph);
        Assert.Equal(GhRecipeStage.Canonical.Select(s => s.Id), plan.Groups.Select(g => g.StageId));
        Assert.Equal(graph.Components.Select(c => c.InstanceGuid).Order(), plan.NodeMoves.Select(m => m.InstanceGuid));
        Assert.Equal("Rotation Angle", Assert.Single(plan.NicknameSuggestions).SuggestedNickName);
        Assert.Empty(engine.Plan(graph, false).NicknameSuggestions);
        Assert.Equal(plan.NodeMoves, engine.Plan(graph with { Components = graph.Components.Reverse().ToArray() }).NodeMoves);
        foreach (var a in plan.NodeMoves)
            foreach (var b in plan.NodeMoves.Where(b => a.InstanceGuid.CompareTo(b.InstanceGuid) < 0))
                Assert.True(a.Bounds.X + a.Bounds.Width <= b.Bounds.X || b.Bounds.X + b.Bounds.Width <= a.Bounds.X ||
                    a.Bounds.Y + a.Bounds.Height <= b.Bounds.Y || b.Bounds.Y + b.Bounds.Height <= a.Bounds.Y);
        var custom = graph with { Components = graph.Components.Select(c => c with { NickName = "Tower_Height_m" }).ToArray() };
        Assert.Empty(engine.Plan(custom).NicknameSuggestions);
        var noPort = graph with { Wires = graph.Wires.Select(w => w with { TargetPortName = null }).ToArray() };
        Assert.Empty(engine.Plan(noPort).NicknameSuggestions);
    }
    [Fact]
    public void UnknownPluginsRemainInPlanAndBrokenWiresAndCyclesAreReported()
    {
        var g = Messy(); var wire = g.Wires[0];
        var unknown = g.Components[0] with { TypeGuid = Guid.NewGuid(), InstanceGuid = Guid.NewGuid(), Name = "Third party", Width = 630 };
        var withUnknown = g with { Components = [..g.Components, unknown] };
        var engine = new GhCanvasTidyEngine();
        Assert.True(engine.Plan(withUnknown).NodeMoves.Single(m => m.InstanceGuid == unknown.InstanceGuid).Bounds.Width >= 630);
        Assert.Equal("gh.recipe.endpoint", Assert.Throws<InvalidOperationException>(() => engine.Plan(g with
            { Wires = [wire with { SourceComponentGuid = null }] })).Data["i18nKey"]);
        Assert.Equal("gh.recipe.cycle", Assert.Throws<InvalidOperationException>(() => engine.Plan(g with
            { Wires = [wire, wire with { SourceComponentGuid = wire.TargetComponentGuid, TargetComponentGuid = wire.SourceComponentGuid!.Value }] })).Data["i18nKey"]);
    }
    [Theory]
    [InlineData("en", "No messages were saved", "Saved diagnostics", "Diagnostics: 0 errors")]
    [InlineData("zh-CN", "没有已保存的消息", "已保存的诊断", "诊断：0 个错误")]
    public void OfflineDiagnosticsIdentifySavedEvidenceAndUnavailableRuntime(string locale, string none, string saved, string live)
    {
        var g = Messy() with { Diagnostics = [], RuntimeDiagnosticsAvailable = false };
        var explain = new GhGraphExplainer();
        Assert.Contains(none, explain.Explain(g, locale: locale).DiagnosticsSummary);
        Assert.Contains(saved, explain.Explain(g with { Diagnostics = [new(null, GhDiagnosticLevel.Error, "saved", "archive")] },
            locale: locale).DiagnosticsSummary);
        Assert.Contains(live, explain.Explain(g with { RuntimeDiagnosticsAvailable = true }, locale: locale).DiagnosticsSummary);
    }

    [Theory]
    [InlineData("en", "Key inputs")][InlineData("zh-CN", "主要输入")]
    public void BilingualStructuralSummaryUsesRealEvidenceAndCapsUtf8(string locale, string expected)
    {
        var g = Messy(); var explanation = new GhGraphExplainer().Explain(g, locale: locale);
        Assert.Contains(expected, explanation.MarkdownSummary); Assert.Equal(5, explanation.StageBreakdown.Count);
        Assert.NotEmpty(explanation.OutputTargets); Assert.NotEmpty(explanation.DiagnosticsSummary);
        Assert.True(Encoding.UTF8.GetByteCount(GhGraphExplainer.Cap(string.Concat(Enumerable.Repeat("🌳", 10000)))) <= 16384);
    }
    [Theory]
    [InlineData("{}", true)][InlineData("{\"applyLayout\":false}", true)][InlineData("{\"applyLayout\":true}", false)]
    [InlineData("{\"applyLayout\":\"false\"}", false)][InlineData("{\"applyLayout\":true,\"applyLayout\":false}", false)]
    public void ToolGateResolvesReadOnlyFromExactArguments(string json, bool readOnly)
    {
        using var args = JsonDocument.Parse(json);
        var descriptor = GrasshopperToolDefinitions.ForLocale().Single(d => d.Name == "gh_tidy_and_explain").ForArguments(args.RootElement);
        Assert.Equal(readOnly, descriptor.ReadOnly); Assert.Equal(!readOnly, descriptor.Destructive);
    }
    [Fact]
    public void NativeReadbackExemptsOnlyOwnedChanges()
    {
        const string original = """<chunk><items count="2"><item name="NickName">Slider</item><item name="Value">9</item></items><chunks><chunk name="Attributes"><items count="1"><item name="Pivot">10</item></items></chunk></chunks></chunk>""";
        var moved = original.Replace(">10<", ">30<").Replace("Slider", "Rotation Angle");
        string Fingerprint(string xml) => GrasshopperGraphRevisionInput.PersistentXml(xml, true, true);
        Assert.Equal(Fingerprint(original), Fingerprint(moved));
        Assert.NotEqual(Fingerprint(original), Fingerprint(moved.Replace(">9<", ">11<")));
        var userData = original.Replace("<chunks>", """<chunks><chunk name="ThirdPartyData"><chunks>""")
            .Replace("</chunks></chunk>", "</chunks></chunk></chunks></chunk>");
        Assert.NotEqual(Fingerprint(userData), Fingerprint(userData.Replace(">10<", ">30<")));
        Assert.NotEqual(GrasshopperGraphRevisionInput.PersistentXml(original), GrasshopperGraphRevisionInput.PersistentXml(moved));
    }
}
