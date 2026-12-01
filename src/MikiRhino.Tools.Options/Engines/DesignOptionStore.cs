using System.Collections.ObjectModel;
using System.Globalization;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Tools.Options.Localization;
using MikiRhino.Tools.Options.Models;

namespace MikiRhino.Tools.Options.Engines;

/// <summary>UI-thread-owned immutable snapshots. Native work must succeed before a transition is recorded.</summary>
public sealed class DesignOptionStore(string locale = "en")
{
    private sealed record Entry(DesignOptionSet Set, DesignOptionBinding Binding);
    private readonly Dictionary<string, Entry> _sets = new(StringComparer.Ordinal);
    public IReadOnlyList<DesignOptionSet> Sets => Array.AsReadOnly(_sets.Values.Select(x => x.Set).ToArray());

    public DesignOptionSet Present(DesignOptionSet candidate, DesignOptionBinding binding)
    {
        if (candidate is null || binding is null || candidate.IsResolved || candidate.ActiveOptionId is not null ||
            candidate.Resolution != DesignOptionResolution.Pending || !DesignOptionContract.Identifier(candidate.SetId) ||
            !DesignOptionContract.Text(candidate.Title, 256) || candidate.Options is not { Count: >= 2 and <= 4 } ||
            candidate.Options.Any(x => x is null || x.Metrics is null || !Enum.IsDefined(x.SourceKind) || !DesignOptionContract.Option(x.ToPayload())) ||
            binding.DocumentSerial == 0 || string.IsNullOrWhiteSpace(binding.DocumentRevision)) throw Error("options.invalid");
        var options = Array.AsReadOnly(candidate.Options.OrderBy(x => x.Code, StringComparer.Ordinal).Select(Freeze).ToArray());
        if (!options.Select(x => x.Code).SequenceEqual(new[] { "A", "B", "C", "D" }.Take(options.Count)) ||
            options.Select(x => x.OptionId).Distinct(StringComparer.Ordinal).Count() != options.Count) throw Error("options.invalid");
        var snapshot = candidate with { Options = options };
        if (!DesignOptionContract.Set(Payload(snapshot, binding.DocumentSerial)) || _sets.ContainsKey(snapshot.SetId)) throw Error("options.invalid");
        if (_sets.Values.Any(x => !x.Set.IsResolved)) throw Error("options.limit");
        var gh = options.Where(x => x.SourceKind == DesignOptionSourceKind.GrasshopperParameters).ToArray();
        if (gh.Length > 0 && (gh.Any(x => x.TargetId != binding.GrasshopperRuntimeId) ||
            string.IsNullOrWhiteSpace(binding.GrasshopperRevision) || gh.Skip(1).Any(x => !x.ParameterValues!.Keys.Order(StringComparer.Ordinal)
                .SequenceEqual(gh[0].ParameterValues!.Keys.Order(StringComparer.Ordinal))))) throw Error("options.invalid");
        if (_sets.Count >= 16) _sets.Remove(_sets.First(x => x.Value.Set.IsResolved).Key);
        _sets.Add(snapshot.SetId, new(snapshot, binding));
        return snapshot;
    }

    public DesignOptionSet Get(string setId) => EntryFor(setId).Set;
    public DesignOptionBinding Binding(string setId) => EntryFor(setId).Binding;
    public DesignOption Require(string setId, string optionId, DesignOptionBinding current, bool commit = false)
    {
        var entry = EntryFor(setId);
        if (entry.Set.IsResolved) throw Error("options.resolved");
        if (entry.Binding != current) throw Error("options.stale");
        var option = entry.Set.Options.SingleOrDefault(x => x.OptionId == optionId) ?? throw Error("options.missing");
        if (commit && entry.Set.ActiveOptionId != optionId) throw Error("options.previewRequired");
        return option;
    }
    public DesignOptionSet Preview(string setId, string optionId, DesignOptionBinding current)
    {
        Require(setId, optionId, current);
        return Update(setId, Get(setId) with { ActiveOptionId = optionId });
    }
    public DesignOptionSet Commit(string setId, string optionId, DesignOptionBinding validatedBinding)
    {
        Require(setId, optionId, validatedBinding, commit: true);
        return Update(setId, Get(setId) with { IsResolved = true, Resolution = DesignOptionResolution.Committed });
    }
    public DesignOptionSet ClearPreview(string setId)
    {
        var set = Get(setId); if (set.IsResolved) throw Error("options.resolved");
        return Update(setId, set with { ActiveOptionId = null });
    }
    public DesignOptionSet Discard(string setId)
    {
        var set = Get(setId); if (set.IsResolved) throw Error("options.resolved");
        return Update(setId, set with { ActiveOptionId = null, IsResolved = true, Resolution = DesignOptionResolution.Discarded });
    }
    public IReadOnlyList<DesignOptionSet> Invalidate()
    {
        var pending = _sets.Values.Where(x => !x.Set.IsResolved).Select(x => x.Set).ToArray();
        return Array.AsReadOnly(pending.Select(x => Update(x.SetId, x with { ActiveOptionId = null, IsResolved = true, Resolution = DesignOptionResolution.Stale })).ToArray());
    }
    public DesignOptionSetPayload Payload(string setId) => Payload(Get(setId), Binding(setId).DocumentSerial);
    public static DesignOptionComparison Compare(DesignOptionSet set)
    {
        var baseline = set.Options.Single(x => x.Code == "A").Metrics;
        var best = set.Options.Where(x => x.Metrics.GfaM2.HasValue).OrderByDescending(x => x.Metrics.GfaM2).ThenBy(x => x.Code, StringComparer.Ordinal).FirstOrDefault()?.OptionId;
        var lowest = set.Options.Where(x => x.Metrics.OpenBimIssues.HasValue).OrderBy(x => x.Metrics.OpenBimIssues).ThenBy(x => x.Code, StringComparer.Ordinal).FirstOrDefault()?.OptionId;
        return new(best, lowest, Array.AsReadOnly(set.Options.Select(x => new DesignOptionDeltaPayload(x.OptionId,
            x.Metrics.GfaM2 - baseline.GfaM2, x.Metrics.WwrPct - baseline.WwrPct, x.Metrics.Far - baseline.Far,
            x.Metrics.OpenBimIssues - baseline.OpenBimIssues)).ToArray()));
    }
    private static DesignOptionSetPayload Payload(DesignOptionSet set, uint serial)
    {
        var comparison = Compare(set);
        return new(set.SetId, set.Title, set.ActiveOptionId, set.IsResolved, Array.AsReadOnly(set.Options.Select(x => x.ToPayload()).ToArray()),
            serial.ToString(CultureInfo.InvariantCulture), set.Resolution.ToString(), new(comparison.BestGfaOptionId, comparison.LowestIssuesOptionId, comparison.Deltas));
    }
    private Entry EntryFor(string id) => DesignOptionContract.Identifier(id) && _sets.TryGetValue(id, out var entry) ? entry : throw Error("options.missing");
    private DesignOptionSet Update(string id, DesignOptionSet set) { _sets[id] = EntryFor(id) with { Set = set }; return set; }
    private static DesignOption Freeze(DesignOption value) => value with
    {
        Metrics = value.Metrics with { CustomMetrics = value.Metrics.CustomMetrics is null ? null : new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(value.Metrics.CustomMetrics, StringComparer.Ordinal)) },
        ParameterValues = value.ParameterValues is null ? null : new ReadOnlyDictionary<string, double>(new Dictionary<string, double>(value.ParameterValues, StringComparer.Ordinal)),
        PreviewObjectIds = value.PreviewObjectIds is null ? null : Array.AsReadOnly(value.PreviewObjectIds.Select(x => Guid.Parse(x).ToString("D")).ToArray())
    };
    private InvalidOperationException Error(string key) => OptionsI18n.Error(key, locale);
}
