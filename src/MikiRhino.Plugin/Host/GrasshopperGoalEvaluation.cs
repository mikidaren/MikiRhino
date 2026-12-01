using System.Text.Json;
using MikiRhino.Skills.Loading;
using MikiRhino.Tools.Analysis.Models;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Plugin.Host;

internal sealed partial class GrasshopperToolsAdapter
{
    private static readonly GoalGraphOwnership GoalOwnership = new();

    internal (string RuntimeId, string Revision, IGoalSeekEvaluator Evaluator) BindGoal(GoalSeekRequest request, CancellationToken bindingCancellation)
    {
        var document = ActiveDocument();
        var runtime = RuntimeId(document);
        RequireIdentity(document, runtime); RequireIdle(document);
        string? verifiedSkillId = null;
        if (runtime != request.TargetId && !Guid.TryParse(request.TargetId, out _))
        {
            if (ulong.TryParse(request.TargetId, out _)) throw Error("gh.documentChanged");
            // A packaged slug must match the actual managed recipe, not just a canvas title or document GUID.
            var root = Path.GetDirectoryName(typeof(GrasshopperToolsAdapter).Assembly.Location)!;
            var skill = new SkillLoader().Load(Path.Combine(root, "skills", "parametric")).Skills.SingleOrDefault(s => s.Id == request.TargetId);
            var source = skill is null ? null : GrasshopperParametricSkillSource.Read(skill, root, locale);
            var managed = Managed(document);
            if (source is null || GraphRevision(document) != managed.Revision ||
                new GhGraphCompiler().CompileToGhx(managed.Plan.Recipe, new GhAutoLayoutEngine().Layout(managed.Plan.Recipe)) != source.Archive)
                throw Error("gh.documentChanged");
            verifiedSkillId = skill!.Id;
        }
        var documentId = Get<Guid>(document, "DocumentID");
        var (graph, revision) = GoalOwnership.CaptureAndBind(document, request, runtime, documentId, host.DocumentSerial,
            () => ManagedGraphs.TryGetValue(document, out var owner) ? owner.RhinoSerial : null, verifiedSkillId, locale, () =>
            {
                var snapshot = ReadGraph(document);
                var sourceRevision = ParameterRevision(document);
                RequireIdentity(document, runtime); RequireIdle(document);
                if (Get<Guid>(document, "DocumentID") != documentId) throw Error("gh.documentChanged");
                bindingCancellation.ThrowIfCancellationRequested();
                return (snapshot, sourceRevision);
            });
        return (runtime, revision, new GoalEvaluator((values, token) =>
        {
            RequireIdentity(document, runtime); RequireIdle(document); RequireRevision(document, revision);
            var patches = new GhParameterPatchPlanner().Plan(graph, values.Select(v =>
                new GhParameterRequest(v.Key, JsonSerializer.SerializeToElement(v.Value))).ToArray(), locale: locale);
            var metrics = new Dictionary<string, double>(StringComparer.Ordinal);
            if (patches.Any(p => !p.ClampedOrValid || !graph.Parameters.Any(c =>
                c.InstanceGuid == p.InstanceGuid && c.Kind == GhParameterKind.Slider))) return metrics;
            var receipt = ApplyParameters(document, patches, token, previewOnly: true, expectedRevision: revision, measure: capture =>
            {
                foreach (var constraint in request.Constraints)
                {
                    token.ThrowIfCancellationRequested();
                    var key = constraint.MetricName.Replace("_", "").Replace(" ", "").ToLowerInvariant();
                    double? value;
                    if (key == "previewheightm")
                    {
                        var bounds = capture.EvaluatedBounds();
                        value = bounds.IsValid && RhinoCadHost.MetresPerUnit(host.BoundDocument()) is { } scale
                            ? (bounds.Max.Z - bounds.Min.Z) * scale : null;
                    }
                    else value = key switch
                    {
                        "gfam2" => SolvedMetric(document, "gfam2", "gfa(m²)", "gfa(m2)"),
                        "wwrpct" => SolvedMetric(document, "wwrpct", "wwr%", "wwr(%)"),
                        _ => SolvedMetric(document, key)
                    };
                    if (value is not { } observed || !double.IsFinite(observed)) continue;
                    if (key == "gfam2" && observed < 0 || key == "wwrpct" && observed is < 0 or > 100) continue;
                    metrics.Add(constraint.MetricName, observed);
                }
            });
            // An unsuccessful or unverified trial cannot contribute metrics or a selectable option.
            RequireIdentity(document, runtime); RequireIdle(document); RequireRevision(document, revision);
            if (!receipt.Success) metrics.Clear();
            return metrics;
        }));
    }

    private double? SolvedMetric(object document, params string[] aliases)
    {
        bool Matches(object? value) => value is string name &&
            aliases.Contains(name.Replace(" ", "").Replace("_", "").ToLowerInvariant(), StringComparer.Ordinal);
        List<object>? matched = null;
        foreach (var obj in Objects(document))
        {
            var parameters = GetOptional(obj, "Params");
            // Independent sliders and unconnected panels are inputs, never measured solver outputs.
            if (parameters is null && !Enumerate(GetOptional(obj, "Sources")).Any()) continue;
            var outputs = parameters is null ? [obj] : Enumerate(GetOptional(parameters, "Output")).ToArray();
            var rows = Matches(GetOptional(obj, "NickName")) ? outputs : outputs.Where(port =>
                Matches(GetOptional(port, "NickName")) || Matches(GetOptional(port, "Name"))).ToArray();
            if (rows.Length == 0) continue;
            if (matched is not null || GetOptional(obj, "Locked") is true) return null;
            matched = [.. rows];
        }
        return matched is null ? null : ReadScalarMetric(matched);
    }

    private sealed class GoalEvaluator(Func<IReadOnlyDictionary<string, double>, CancellationToken,
        IReadOnlyDictionary<string, double>> evaluate) : IGoalSeekEvaluator
    {
        public IReadOnlyDictionary<string, double> Evaluate(IReadOnlyDictionary<string, double> parameters, CancellationToken token) =>
            evaluate(parameters, token);
    }
}
