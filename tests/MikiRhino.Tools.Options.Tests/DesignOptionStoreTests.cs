using System.Collections.ObjectModel;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Tools.Options.Engines;
using MikiRhino.Tools.Options.Models;

namespace MikiRhino.Tools.Options.Tests;

public sealed class DesignOptionStoreTests
{
    internal const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==";
    internal static readonly DesignOptionBinding Binding = new(42, "scene-v1");
    internal static DesignOption Option(string code, double? gfa = null, int? issues = null) => new("option-" + code, code,
        "Option " + code, "Source geometry is preserved", Png, new(gfa, 40, 2, issues, true),
        DesignOptionSourceKind.RhinoPreviewGeometry, "42", PreviewObjectIds: [Guid.NewGuid().ToString("D")]);
    internal static DesignOptionSet Set(params DesignOption[] options) => new("set-1", "Courtyard comparison", null, false,
        options.Length == 0 ? [Option("A", 1000, 3), Option("B", 1200, 1)] : options);
    internal static DesignOptionStore Store()
    {
        var store = new DesignOptionStore(); store.Present(Set(), Binding); return store;
    }

    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(5)]
    public void RejectsOptionCountsOutsideTwoToFour(int count)
    {
        var options = Enumerable.Range(0, count).Select(index => Option(((char)('A' + index)).ToString())).ToArray();
        Assert.Throws<InvalidOperationException>(() => new DesignOptionStore().Present(new("set", "Comparison", null, false, options), Binding));
    }

    [Fact]
    public void RejectsDuplicateCodesIdsInvalidIdentifiersAndMixedSourcePayloads()
    {
        var a = Option("A"); var b = Option("B");
        DesignOptionSet[] invalid = [Set(a, b with { Code = "A" }), Set(a, b with { OptionId = a.OptionId }),
            Set(a, b with { Code = "D" }), Set(a, b) with { SetId = "../escape" },
            Set(a, b with { ParameterValues = new Dictionary<string, double> { ["height"] = 30 } }),
            Set(a, b with { PreviewObjectIds = [Guid.Empty.ToString()] }),
            Set(a, b with { SourceKind = (DesignOptionSourceKind)99 })];
        foreach (var candidate in invalid) Assert.Throws<InvalidOperationException>(() => new DesignOptionStore().Present(candidate, Binding));
    }

    [Theory]
    [InlineData("https://example.test/tracking.png")]
    [InlineData("data:image/svg+xml;base64,PHN2Zz4=")]
    [InlineData("data:image/png;base64,iVBORw0KGgo=")]
    public void RejectsUnsafeIncompleteAndOversizedThumbnails(string image)
    {
        Assert.Throws<InvalidOperationException>(() => new DesignOptionStore().Present(Set(Option("A"), Option("B") with { ThumbnailDataUrl = image }), Binding));
        Assert.False(DesignOptionContract.Thumbnail(Png + new string('A', 1024 * 1024)));
        var bytes = Convert.FromBase64String(Png[ViewportMarkupAttachment.PngPrefix.Length..]); bytes[45] ^= 1;
        Assert.False(DesignOptionContract.Thumbnail(ViewportMarkupAttachment.PngPrefix + Convert.ToBase64String(bytes)));
        Assert.True(DesignOptionContract.Thumbnail(Png));
    }

    [Fact]
    public void RejectsNonfiniteNegativeOutOfRangeAndUnboundedMetrics()
    {
        DesignOptionMetrics[] invalid = [new(GfaM2: double.NaN), new(Far: double.PositiveInfinity), new(GfaM2: -1),
            new(WwrPct: 100.01), new(OpenBimIssues: -1), new(CustomMetrics: new Dictionary<string, string> { ["__proto__"] = "x" }),
            new(CustomMetrics: Enumerable.Range(0, 17).ToDictionary(x => x.ToString(), _ => "value"))];
        foreach (var metrics in invalid) Assert.Throws<InvalidOperationException>(() => new DesignOptionStore().Present(Set(Option("A"), Option("B") with { Metrics = metrics }), Binding));
    }

    [Fact]
    public void ComputesDeltasFromAHandlesMissingValuesAndBreaksTiesByCode()
    {
        var a = Option("A", 1000, 4); var b = Option("B", 1200, 1) with { Metrics = new(1200, 55, 2.4, 1, false) };
        var c = Option("C", 1200, null) with { Metrics = new(1200, null, null, null) };
        var set = new DesignOptionStore().Present(Set(c, b, a), Binding);
        Assert.Equal(new[] { "A", "B", "C" }, set.Options.Select(x => x.Code));
        var comparison = DesignOptionStore.Compare(set);
        Assert.Equal(b.OptionId, comparison.BestGfaOptionId); Assert.Equal(b.OptionId, comparison.LowestIssuesOptionId);
        var delta = comparison.Deltas.Single(x => x.OptionId == b.OptionId);
        Assert.Equal(200, delta.GfaM2); Assert.Equal(15, delta.WwrPct); Assert.Equal(.4, delta.Far!.Value, 10); Assert.Equal(-3, delta.OpenBimIssues);
        var missing = comparison.Deltas.Single(x => x.OptionId == c.OptionId); Assert.Null(missing.WwrPct); Assert.Null(missing.Far); Assert.Null(missing.OpenBimIssues);
        var empty = DesignOptionStore.Compare(Set(Option("A"), Option("B"))); Assert.Null(empty.BestGfaOptionId); Assert.Null(empty.LowestIssuesOptionId);
    }

    [Fact]
    public void FreezesCallerOwnedListsDictionariesAndPreviousSnapshots()
    {
        var values = new Dictionary<string, double> { ["height"] = 20 };
        var metrics = new Dictionary<string, string> { ["Energy"] = "60" };
        var a = Option("A") with { SourceKind = DesignOptionSourceKind.GrasshopperParameters, TargetId = "9", PreviewObjectIds = null,
            ParameterValues = values, Metrics = new(CustomMetrics: metrics) };
        var b = a with { Code = "B", OptionId = "option-B" };
        var options = new List<DesignOption> { a, b };
        var binding = Binding with { GrasshopperRuntimeId = "9", GrasshopperRevision = "gh-v1" };
        var store = new DesignOptionStore(); var before = store.Present(Set() with { Options = options }, binding);
        values["height"] = 999; metrics["Energy"] = "changed"; options.Clear();
        Assert.Equal(20, before.Options[0].ParameterValues!["height"]); Assert.Equal("60", before.Options[0].Metrics.CustomMetrics!["Energy"]);
        Assert.Throws<NotSupportedException>(() => ((IList<DesignOption>)before.Options).Clear());
        Assert.IsType<ReadOnlyDictionary<string, double>>(before.Options[0].ParameterValues);
        store.Preview("set-1", "option-B", binding); Assert.Null(before.ActiveOptionId); Assert.Equal("option-B", store.Get("set-1").ActiveOptionId);
    }

    [Fact]
    public void GhVariantsRequireSameRuntimeRevisionAndParameterKeys()
    {
        var a = Option("A") with { SourceKind = DesignOptionSourceKind.GrasshopperParameters, PreviewObjectIds = null,
            TargetId = "9", ParameterValues = new Dictionary<string, double> { ["height"] = 20 } };
        var b = a with { Code = "B", OptionId = "option-B", ParameterValues = new Dictionary<string, double> { ["width"] = 30 } };
        var binding = Binding with { GrasshopperRuntimeId = "9", GrasshopperRevision = "gh-v1" };
        Assert.Throws<InvalidOperationException>(() => new DesignOptionStore().Present(Set(a, b), binding));
        b = b with { ParameterValues = new Dictionary<string, double> { ["height"] = 30 } };
        Assert.Throws<InvalidOperationException>(() => new DesignOptionStore().Present(Set(a, b), Binding));
        var store = new DesignOptionStore(); store.Present(Set(a, b), binding);
        Assert.Throws<InvalidOperationException>(() => store.Preview("set-1", a.OptionId, binding with { GrasshopperRevision = "gh-v2" }));
        Assert.Throws<InvalidOperationException>(() => store.Preview("set-1", a.OptionId, binding with { GrasshopperRuntimeId = "10" }));
        Assert.Null(store.Get("set-1").ActiveOptionId);
    }

    [Fact]
    public void CommitRequiresSelectedPreviewAndLocksEveryFurtherTransition()
    {
        var store = Store();
        Assert.Throws<InvalidOperationException>(() => store.Commit("set-1", "option-A", Binding));
        store.Preview("set-1", "option-B", Binding);
        Assert.Throws<InvalidOperationException>(() => store.Commit("set-1", "option-A", Binding));
        var committed = store.Commit("set-1", "option-B", Binding);
        Assert.True(committed.IsResolved); Assert.Equal(DesignOptionResolution.Committed, committed.Resolution);
        Assert.Equal("option-B", committed.ActiveOptionId);
        Assert.Throws<InvalidOperationException>(() => store.Preview("set-1", "option-A", Binding));
        Assert.Throws<InvalidOperationException>(() => store.Commit("set-1", "option-B", Binding));
        Assert.Throws<InvalidOperationException>(() => store.Discard("set-1"));
        Assert.True(DesignOptionContract.Set(store.Payload("set-1")));
    }

    [Fact]
    public void DiscardAndStaleDocumentsResolveWithoutNativeWrites()
    {
        var store = Store();
        Assert.Throws<InvalidOperationException>(() => store.Preview("set-1", "option-A", Binding with { DocumentSerial = 43 }));
        Assert.Throws<InvalidOperationException>(() => store.Preview("set-1", "option-A", Binding with { DocumentRevision = "scene-v2" }));
        var discarded = store.Discard("set-1"); Assert.Equal(DesignOptionResolution.Discarded, discarded.Resolution); Assert.Null(discarded.ActiveOptionId);
        store.Present(Set() with { SetId = "set-2" }, Binding); var stale = Assert.Single(store.Invalidate());
        Assert.Equal(DesignOptionResolution.Stale, stale.Resolution); Assert.True(stale.IsResolved); Assert.Empty(store.Invalidate());
    }

    [Fact]
    public void FailedNativeOperationsDoNotAdvanceTheStoreAndStaleInputNeverDispatches()
    {
        var store = Store(); var calls = 0;
        ToolCallResult Native(DesignOption _) { calls++; return new(false, "{}"); }
        var failed = DesignOptionOperation.Execute(store, "set-1", "option-B", Binding, false, Native);
        Assert.False(failed.Success); Assert.Null(store.Get("set-1").ActiveOptionId); Assert.Equal(1, calls);
        Assert.Throws<InvalidOperationException>(() => DesignOptionOperation.Execute(store, "set-1", "option-B", Binding with { DocumentRevision = "new" }, false, Native));
        Assert.Equal(1, calls);
        store.Preview("set-1", "option-B", Binding);
        Assert.Throws<IOException>(() => DesignOptionOperation.Execute(store, "set-1", "option-B", Binding, true, _ => throw new IOException()));
        Assert.False(store.Get("set-1").IsResolved);
        var committed = DesignOptionOperation.Execute(store, "set-1", "option-B", Binding, true, _ => new(true, "{}"));
        Assert.True(committed.Success); Assert.True(store.Get("set-1").IsResolved);
    }
}
