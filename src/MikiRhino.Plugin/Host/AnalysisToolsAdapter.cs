using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;
using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.UI;
using MikiRhino.Tools.Analysis.Engines;
using MikiRhino.Tools.Analysis.Localization;
using MikiRhino.Tools.Analysis.Models;
using MikiRhino.Tools.Options.Models;
using Rhino;
using Rhino.Geometry;

namespace MikiRhino.Plugin.Host;

internal sealed class AnalysisToolsAdapter(RhinoCadHost host, RhinoPreviewConduit preview, OptionsToolsAdapter options, string locale)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };

    internal ToolCallResult Invoke(string name, JsonElement args, CancellationToken token)
    {
        var doc = host.BoundDocument();
        token.ThrowIfCancellationRequested();
        if (name == "parametric_goal_seek")
        {
            var request = args.Deserialize<GoalSeekRequest>(Json)!;
            var sourceRevision = ParameterInteractionController.DocumentRevision(doc);
            var gh = new GrasshopperToolsAdapter(host, locale);
            var (runtimeId, revision, evaluator) = gh.BindGoal(request, token);
            var result = new GoalSeekOptimizer(locale).Optimize(request, evaluator, token);
            host.RequirePreviewUnchanged();
            if (ParameterInteractionController.DocumentRevision(host.BoundDocument()) != sourceRevision)
                throw HostMessages.Error("host.documentChanged", locale);
            var set = request.PresentOptions ? GoalSeekOptionSet.Create(result, runtimeId, locale) : null;
            JsonElement? designOptions = null;
            if (set is not null)
            {
                var binding = new DesignOptionBinding(host.DocumentSerial, sourceRevision, runtimeId, revision);
                var receipt = options.Present(set, token, binding);
                using var response = JsonDocument.Parse(receipt.ContentText);
                designOptions = response.RootElement.GetProperty("designOptions").Clone();
            }
            return Result(new { result.TotalEvaluations, result.FeasibleCount, result.Candidates, designOptions, runtimeId, sourceRevision, grasshopperRevision = revision,
                notice = request.PresentOptions && set is null ? AnalysisI18n.Text("analysis.few", locale) : null });
        }
        var scale = RhinoCadHost.MetresPerUnit(doc) ?? throw AnalysisI18n.Error("analysis.scene", locale);
        if (!(doc.ModelAbsoluteTolerance > 0 && double.IsFinite(doc.ModelAbsoluteTolerance))) throw AnalysisI18n.Error("analysis.scene", locale);
        using var scene = new AnalysisScene(doc, scale, locale, token);
        if (name == "analysis_solar_hours")
        {
            var request = args.Deserialize<SolarAnalysisRequest>(Json)!;
            var report = new SolarAnalysisEngine(locale).AnalyzeAsync(request, scene, token).GetAwaiter().GetResult();
            Heatmap(doc, scale, request.SamplePoints, report.PointResults.Select(p => p.Color).ToArray(), report.HudSuggestions, token);
            return Result(report);
        }
        var view = args.Deserialize<ViewQualityRequest>(Json)!;
        var views = new ViewQualityEngine(locale).AnalyzeAsync(view, scene, token).GetAwaiter().GetResult();
        Heatmap(doc, scale, view.SamplePoints, views.PointResults.Select(p => p.Color).ToArray(), views.HudSuggestions, token);
        return Result(views);
    }

    private void Heatmap(RhinoDoc doc, double scale, IReadOnlyList<AnalysisSamplePoint> points, AnalysisColor[] colors,
        IReadOnlyList<AnalysisCallout> extrema, CancellationToken token)
    {
        using var mesh = new Mesh();
        mesh.Vertices.UseDoublePrecisionVertices = true;
        // Separate tangent-plane patches preserve gaps between irregular samples and never interpolate across buildings.
        var radius = Math.Max(0.12 / scale, 4 * doc.ModelAbsoluteTolerance);
        for (var i = 0; i < points.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var p = points[i];
            var centre = new Point3d(p.Position.X / scale, p.Position.Y / scale, p.Position.Z / scale);
            var plane = new Plane(centre, new Vector3d(p.Normal.X, p.Normal.Y, p.Normal.Z));
            if (!plane.IsValid) throw AnalysisI18n.Error("analysis.invalid", locale);
            var n = mesh.Vertices.Count;
            foreach (var (x,y) in new[] { (-1,-1), (1,-1), (1,1), (-1,1) })
            {
                mesh.Vertices.Add(plane.PointAt(x * radius, y * radius, 2 * doc.ModelAbsoluteTolerance));
                mesh.VertexColors.Add(Color.FromArgb(colors[i].R, colors[i].G, colors[i].B));
            }
            mesh.Faces.AddFace(n,n+1,n+2,n+3);
        }
        token.ThrowIfCancellationRequested(); host.BoundDocument();
        preview.SetHeatmap(mesh, extrema.Select((e, i) => new HudCallout(null, new(e.Position.X, e.Position.Y, e.Position.Z),
            e.Label, i == 0 ? HudSeverity.Info : HudSeverity.Success)));
    }

    private static ToolCallResult Result(object payload) => new(true, JsonSerializer.Serialize(payload, Json));
}
