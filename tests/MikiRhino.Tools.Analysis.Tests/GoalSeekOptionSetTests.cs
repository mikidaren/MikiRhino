using MikiRhino.Plugin.Host;
using MikiRhino.Tools.Analysis.Models;
using MikiRhino.Tools.Options.Engines;
using MikiRhino.Tools.Options.Models;

namespace MikiRhino.Tools.Analysis.Tests;

public sealed class GoalSeekOptionSetTests
{
    [Fact]
    public void OnlyMeasuredCompliantAlternativesEnterStoreAndKeepTheirSourceRevision()
    {
        GoalSeekCandidate Trial(double x, bool feasible) => new("", new Dictionary<string,double>{["width"] = x},
            new Dictionary<string,double>{["GFA_m2"]=38000+x, ["PreviewHeightM"]=100+x}, feasible, feasible ? 0 : 1, 0);
        var a = Trial(1,true); var b = Trial(2,true); var invalid = Trial(3,false);
        Assert.Null(GoalSeekOptionSet.Create(new(3,0,[invalid]),"45","en"));
        Assert.Null(GoalSeekOptionSet.Create(new(3,1,[a,invalid]),"45","en"));
        Assert.Null(GoalSeekOptionSet.Create(new(3,2,[a,a with {OptionCode="C"}]),"45","en"));
        var set = GoalSeekOptionSet.Create(new(3,2,[invalid,a,b]),"45","en")!;
        var store = new DesignOptionStore();
        var binding = new DesignOptionBinding(7,"rhino-revision","45","gh-revision");
        store.Present(set,binding);
        var payload = store.Payload(set.SetId);
        Assert.Equal(new[]{"A","B"},payload.Options.Select(c => c.Code));
        Assert.Equal(38001,payload.Options[0].Metrics.GfaM2); Assert.Null(payload.Options[0].Metrics.WwrPct);
        Assert.Equal("101",payload.Options[0].Metrics.CustomMetrics!["PreviewHeightM"]);
        Assert.Equal(1,payload.Options[0].ParameterValues!["width"]);
        var option = set.Options[0].OptionId;
        Assert.Throws<InvalidOperationException>(() => store.Require(set.SetId,option,binding with {GrasshopperRevision="changed"}));
        Assert.Throws<InvalidOperationException>(() => store.Require(set.SetId,option,binding,true));
        store.Preview(set.SetId,option,binding);
        Assert.Equal(option,store.Require(set.SetId,option,binding,true).OptionId);
    }
}
