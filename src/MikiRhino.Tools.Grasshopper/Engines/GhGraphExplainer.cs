using System.Globalization;
using System.Text;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

public sealed record GhGraphExplanation(string Overview, IReadOnlyList<string> KeyInputs,
    IReadOnlyList<string> StageBreakdown, IReadOnlyList<string> OutputTargets, string DiagnosticsSummary, string MarkdownSummary);

public sealed class GhGraphExplainer
{
    public const int MaximumSummaryBytes = 16 * 1024;

    public GhGraphExplanation Explain(GhGraphSnapshot snapshot, GhTidyPlan? tidy = null, string locale = "en")
    {
        tidy ??= new GhCanvasTidyEngine().Plan(snapshot, locale: locale);
        string L(string key) => GhI18n.Text("gh.explain." + key, locale);
        string Format(string key, params object[] args) => string.Format(CultureInfo.InvariantCulture, L(key), args);
        static string Label(GhComponent c) => GhSecretScrubber.Scrub(string.Concat(
            (string.IsNullOrWhiteSpace(c.NickName) ? c.Name : c.NickName).EnumerateRunes().Take(48))).ReplaceLineEndings(" ");
        var byId = snapshot.Components.ToDictionary(n => n.InstanceGuid);
        var targets = snapshot.Wires.Select(w => w.TargetComponentGuid).ToHashSet();
        var sources = snapshot.Wires.Select(w => w.SourceComponentGuid).ToHashSet();
        var inputs = snapshot.Components.Where(n => !targets.Contains(n.InstanceGuid)).OrderBy(n => n.InstanceGuid).Select(Label).ToArray();
        var outputs = snapshot.Components.Where(n => !sources.Contains(n.InstanceGuid)).OrderBy(n => n.InstanceGuid).Select(Label).ToArray();
        var stages = tidy.Groups.Select(g => $"{L(g.StageId)} ({g.NodeIds.Count})" +
            (g.NodeIds.Count == 0 ? "" : " — " + string.Join(", ", g.NodeIds.Take(4).Select(id => Label(byId[Guid.Parse(id)]))))).ToArray();
        var overview = Format("overview", snapshot.Components.Count, snapshot.Wires.Count);
        var diagnostics = !snapshot.RuntimeDiagnosticsAvailable && snapshot.Diagnostics.Count == 0
            ? L("noDiagnostics")
            : Format(snapshot.RuntimeDiagnosticsAvailable ? "diagnostics" : "savedDiagnostics",
                snapshot.Diagnostics.Count(d => d.Level == GhDiagnosticLevel.Error),
                snapshot.Diagnostics.Count(d => d.Level == GhDiagnosticLevel.Warning));
        var slow = snapshot.Components.Where(n => n.SolveTimeMs is > 0).OrderByDescending(n => n.SolveTimeMs)
            .ThenBy(n => n.InstanceGuid).Take(3).Select(n => FormattableString.Invariant($"{Label(n)} ({n.SolveTimeMs:0.##} ms)")).ToArray();
        diagnostics += " " + (slow.Length == 0 ? L("noTiming") : Format("timing", string.Join(", ", slow)));
        // Limit each section so an oversized input list cannot crowd diagnostics or output targets out of the summary.
        string Names(string[] values) => values.Length == 0 ? L("none") : string.Join(", ", values.Take(12)) + (values.Length > 12 ? " …" : "");
        var markdown = string.Join("\n\n", overview, L("inputs") + "\n" + Names(inputs), L("stages") + "\n" + string.Join("\n", stages),
            L("outputs") + "\n" + Names(outputs), diagnostics);
        return new(overview, inputs, stages, outputs, diagnostics, Cap(markdown));
    }

    public static string Cap(string value)
    {
        if (Encoding.UTF8.GetByteCount(value) <= MaximumSummaryBytes) return value;
        var result = new StringBuilder(); var bytes = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            bytes += rune.Utf8SequenceLength;
            if (bytes > MaximumSummaryBytes - 3) break;
            result.Append(rune.ToString());
        }
        return result.Append('…').ToString();
    }
}
