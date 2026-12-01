using System.Text.Json;
using MikiRhino.Tools.Analysis.Engines;
using MikiRhino.Tools.Analysis.Models;

namespace MikiRhino.Tools.Analysis.Tests;

public sealed class GoalSeekOptimizerTests
{
    private static readonly GoalSeekRequest Tower = new("tower",
        [new("floorArea",950,1050,5), new("floors",36,40,1)],
        [new("GfaM2",38000,40000,39000), new("HeightM",MaxValue:120)], 4, 64);
    private sealed class Evaluator(Func<IReadOnlyDictionary<string,double>,IReadOnlyDictionary<string,double>> measure) : IGoalSeekEvaluator
    {
        public List<string> Inputs { get; } = [];
        public IReadOnlyDictionary<string,double> Evaluate(IReadOnlyDictionary<string,double> p, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Inputs.Add(JsonSerializer.Serialize(p));
            return measure(p);
        }
    }

    [Fact]
    public void ReconsidersSecondChoiceWhenItBlocksACompleteDiverseSet()
    {
        var request = new GoalSeekRequest("graph", [new("x", 0, 1, 0.1)], [new("score", MinValue: 0, TargetValue: 0)],
            OptionCount: 3, MaxEvaluations: 32);
        var evaluator = new Evaluator(p => new Dictionary<string, double>
        {
            ["score"] = p["x"] switch { 0 => 0, 0.5 => 1, 0.4 => 2, 0.6 => 3, _ => -1 }
        });
        var result = new GoalSeekOptimizer().Optimize(request, evaluator, default);
        Assert.Equal(11, result.TotalEvaluations);
        Assert.Equal(11, evaluator.Inputs.Distinct().Count());
        Assert.Equal(4, result.FeasibleCount);
        Assert.Equal(new[] { 0d, 0.4, 0.6 }, result.Candidates.Select(c => c.ParameterValues["x"]));
    }

    [Fact]
    public void SearchesActualSteppedInputsRanksTargetsAndSelectsDiverseFeasibleAlternatives()
    {
        var evaluator = new Evaluator(p => new Dictionary<string,double>
            { ["GfaM2"]=p["floorArea"]*p["floors"], ["HeightM"]=3*p["floors"] });
        var optimizer = new GoalSeekOptimizer();
        var run = optimizer.Optimize(Tower, evaluator, default);
        Assert.Equal(64, run.TotalEvaluations); Assert.Equal(64, evaluator.Inputs.Distinct().Count()); Assert.Equal(64, evaluator.Inputs.Count);
        Assert.Equal(new[] { "A","B","C","D" }, run.Candidates.Select(c => c.OptionCode)); Assert.True(run.FeasibleCount >= 4);
        foreach (var candidate in run.Candidates)
        {
            Assert.True(candidate.IsCompliant); Assert.Equal(0, candidate.PenaltyScore);
            Assert.InRange(candidate.Metrics["GfaM2"],38000,40000); Assert.InRange(candidate.Metrics["HeightM"],0,120);
            Assert.Equal(0, (candidate.ParameterValues["floorArea"]-950)%5);
            Assert.Equal(0, candidate.ParameterValues["floors"]%1);
            foreach (var other in run.Candidates.Where(c => c != candidate))
            {
                var squared = Tower.Parameters.Sum(d => Math.Pow((candidate.ParameterValues[d.Name]-other.ParameterValues[d.Name])/(d.Max-d.Min),2));
                Assert.True(Math.Sqrt(squared) >= 0.15);
            }
        }
        Assert.Equal(JsonSerializer.Serialize(run), JsonSerializer.Serialize(optimizer.Optimize(Tower,evaluator,default)));
    }

    [Fact]
    public void InvalidCallsCountExactLatticeExhaustsAndUnmeasuredMetricsStayMissing()
    {
        var evaluator = new Evaluator(p => p["x"] == 0.2 ? new Dictionary<string,double>() :
            new Dictionary<string,double>{["value"]=p["x"]});
        var r = new GoalSeekRequest("fixture", [new("x",0,0.39,0.1)], [new("value",MinValue:5)], 4,64);
        var result = new GoalSeekOptimizer().Optimize(r,evaluator,default);
        Assert.Equal(4,result.TotalEvaluations); Assert.Equal(4,evaluator.Inputs.Count); Assert.Equal(4,evaluator.Inputs.Distinct().Count());
        Assert.Equal(0,result.FeasibleCount); Assert.All(result.Candidates,c => Assert.False(c.IsCompliant));
        Assert.Equal(0.3,result.Candidates[0].ParameterValues["x"]);
        var missing = Assert.Single(result.Candidates, c => c.ParameterValues["x"] == 0.2);
        Assert.Null(missing.PenaltyScore); Assert.Empty(missing.Metrics);
    }

    [Fact]
    public void FailedTrialsRespectSmallBudgetAndCancellationStopsFurtherEvaluation()
    {
        var invalid = new Evaluator(_ => new Dictionary<string,double>());
        var run = new GoalSeekOptimizer().Optimize(Tower with {MaxEvaluations=4},invalid,default);
        Assert.Equal(4,run.TotalEvaluations); Assert.Equal(4,invalid.Inputs.Count); Assert.Equal(0,run.FeasibleCount);
        using var source = new CancellationTokenSource();
        var interrupted = new Evaluator(_ => { source.Cancel(); return new Dictionary<string,double>(); });
        Assert.Throws<OperationCanceledException>(() => new GoalSeekOptimizer().Optimize(Tower,interrupted,source.Token));
        Assert.Single(interrupted.Inputs);
    }

    [Fact]
    public void SoftTargetsNeverOutrankFeasibilityAndFirstOptionMinimizesTargetError()
    {
        var evaluator = new Evaluator(p => new Dictionary<string,double> { ["x"]=p["x"] });
        var request = new GoalSeekRequest("test", [new("x",0,10,1)], [new("x",MinValue:5,TargetValue:2)],4,32);
        var run = new GoalSeekOptimizer().Optimize(request,evaluator,default);
        Assert.Equal(6,run.FeasibleCount); Assert.Equal(5,run.Candidates[0].ParameterValues["x"]);
        Assert.All(run.Candidates,c=>Assert.True(c.IsCompliant));
    }
}
