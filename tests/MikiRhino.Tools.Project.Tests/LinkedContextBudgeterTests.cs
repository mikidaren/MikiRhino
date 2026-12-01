using System.Text.Json;
using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Tests;

public sealed class LinkedContextBudgeterTests
{
    private static LinkedFileEntry Link(string path) => new(path, path, LinkKind.Model3dm, "", DateTimeOffset.UnixEpoch);
    private static LinkedModelSummary Read(LinkedFileEntry link) =>
        new(link.RelativePath, "Meters", 3, new Dictionary<string, int> { ["Brep"] = 7 }, [0, 0, 0, 2, 3, 7]);

    [Fact]
    public void EntryCapOrdersBeforeReadingAndSkipsReferenceImages()
    {
        var reads = new List<string>();
        var input = new[] { Link("b.3dm"), Link("a.png") with { Kind = LinkKind.ReferenceImage }, Link("a.3dm") };
        var result = LinkedContextBudgeter.Collect(input, link => { reads.Add(link.RelativePath); return Read(link); }, 1);
        Assert.True(result.Truncated);
        Assert.Equal(["a.3dm"], reads);
        Assert.Equal("a.3dm", Assert.Single(result.Entries).RelativePath);
    }

    [Fact]
    public void OversizedSummaryRetainsMarkedCompactMetadataWithinActualSerializedByteCap()
    {
        var counts = Enumerable.Range(0, 100).ToDictionary(n => "Type" + n, n => n);
        var result = LinkedContextBudgeter.Collect([Link("模型.3dm")], l => Read(l) with { ObjectCountsByType = counts }, maxBytes: 256);
        Assert.True(result.Truncated);
        Assert.True(Assert.Single(result.Entries).Truncated);
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(result, LinkedContextBudgeter.Json).Length <= 256);
    }

    [Fact]
    public void TinyBudgetStillReturnsValidBoundedEnvelope()
    {
        var result = LinkedContextBudgeter.Collect([Link("模型.3dm")], Read, maxBytes: 64);
        Assert.True(result.Truncated);
        Assert.Empty(result.Entries);
        Assert.True(JsonSerializer.SerializeToUtf8Bytes(result, LinkedContextBudgeter.Json).Length <= 64);
        var complete = LinkedContextBudgeter.Collect([Link("a.3dm")], Read);
        Assert.False(complete.Truncated);
        Assert.Equal(7, Assert.Single(complete.Entries).ObjectCountsByType["Brep"]);
    }
}
