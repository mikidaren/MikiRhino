using MikiRhino.Host.Abstractions;

namespace MikiRhino.Host.Tests;

public sealed class PreviewConduitStateTests
{
    [Fact]
    public void SetPreviewReplacesStateAndSnapshotsInput()
    {
        var state = new PreviewState();
        var first = new PreviewItem(Guid.NewGuid(), PreviewKind.Add, new object());
        var source = new List<PreviewItem> { first };
        state.SetPreview(source); source.Clear();
        Assert.Equal(first, Assert.Single(state.Items));
        state.SetPreview([new PreviewItem(Guid.NewGuid(), PreviewKind.Delete)]);
        Assert.Equal(PreviewKind.Delete, Assert.Single(state.Items).Kind);
    }

    [Fact]
    public void HighlightPreservesDiffAndReplacesOnlyPreviousHighlight()
    {
        var state = new PreviewState();
        var modified = new PreviewItem(Guid.NewGuid(), PreviewKind.Modify);
        var a = Guid.NewGuid(); var b = Guid.NewGuid();
        state.SetPreview([modified]); state.Highlight(a); state.Highlight(b);
        Assert.Equal(2, state.Items.Count);
        Assert.Contains(modified, state.Items);
        Assert.Equal(b, Assert.Single(state.Items, x => x.Kind == PreviewKind.Highlight).ObjectId);
    }

    [Fact]
    public void ClearAndEmptyPreviewAreSafeAndIdempotent()
    {
        var state = new PreviewState();
        state.Clear(); state.SetPreview([]); state.Clear();
        Assert.Empty(state.Items);
        state.Highlight(Guid.NewGuid()); state.Clear(); state.Clear();
        Assert.Empty(state.Items);
    }

    [Theory]
    [InlineData(PreviewKind.Add)]
    [InlineData(PreviewKind.Modify)]
    [InlineData(PreviewKind.Delete)]
    [InlineData(PreviewKind.Highlight)]
    public void AllPreviewKindsArePreserved(PreviewKind kind)
    {
        var state = new PreviewState();
        state.SetPreview([new PreviewItem(Guid.NewGuid(), kind)]);
        Assert.Equal(kind, Assert.Single(state.Items).Kind);
    }

    [Fact]
    public void InvalidReplacementDoesNotDestroyExistingPreview()
    {
        var state = new PreviewState();
        var item = new PreviewItem(Guid.NewGuid(), PreviewKind.Add);
        state.SetPreview([item]);
        Assert.Throws<InvalidOperationException>(() => state.SetPreview([new PreviewItem(Guid.Empty, PreviewKind.Delete)]));
        Assert.Throws<InvalidOperationException>(() => state.SetPreview([new PreviewItem(Guid.NewGuid(), (PreviewKind)99)]));
        Assert.Equal(item, Assert.Single(state.Items));
        Assert.Throws<InvalidOperationException>(() => state.Highlight(Guid.Empty));
    }

    [Theory]
    [InlineData(PreviewKind.Add, PreviewKind.Modify, PreviewKind.Add)]
    [InlineData(PreviewKind.Add, PreviewKind.Delete, null)]
    [InlineData(PreviewKind.Modify, PreviewKind.Delete, PreviewKind.Delete)]
    [InlineData(PreviewKind.Delete, PreviewKind.Add, PreviewKind.Modify)]
    public void SequentialToolChangesComposeIntoOneNetDiff(PreviewKind first, PreviewKind second, PreviewKind? expected)
    {
        var id = Guid.NewGuid();
        var state = new ObjectDiffState();
        state.Apply(Change(id, first));
        state.Apply(Change(id, second));
        if (expected is null) Assert.Empty(state.Items);
        else Assert.Equal(new PreviewItem(id, expected.Value), Assert.Single(state.Items));
    }

    [Fact]
    public void DiffSnapshotsAreSortedIndependentAndClearableAcrossLongSequences()
    {
        var a = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var b = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var state = new ObjectDiffState();
        state.Apply(Change(b, PreviewKind.Add));
        state.Apply(Change(a, PreviewKind.Delete));
        var snapshot = state.Items;
        Assert.Equal(new[] { a, b }, snapshot.Select(item => item.ObjectId));
        state.Apply(Change(a, PreviewKind.Add));
        state.Apply(Change(a, PreviewKind.Modify));
        state.Apply(Change(a, PreviewKind.Delete));
        state.Apply(Change(b, PreviewKind.Delete));
        Assert.Equal(new PreviewItem(a, PreviewKind.Delete), Assert.Single(state.Items));
        Assert.Equal(2, snapshot.Count);
        state.Clear(); state.Clear();
        Assert.Empty(state.Items);
        state.Apply(Change(b, PreviewKind.Add));
        Assert.Equal(PreviewKind.Add, Assert.Single(state.Items).Kind);
    }

    [Fact]
    public void InvalidToolDiffIsRejectedBeforeChangingState()
    {
        var id = Guid.NewGuid();
        var state = new ObjectDiffState();
        state.Apply(Change(id, PreviewKind.Modify));
        Assert.Throws<InvalidOperationException>(() => state.Apply(new ToolCallResult(true, "", CreatedIds: [Guid.NewGuid()], DeletedIds: [Guid.Empty])));
        Assert.Equal(new PreviewItem(id, PreviewKind.Modify), Assert.Single(state.Items));
    }

    private static ToolCallResult Change(Guid id, PreviewKind kind) => new(true, "",
        CreatedIds: kind == PreviewKind.Add ? [id] : null,
        ModifiedIds: kind == PreviewKind.Modify ? [id] : null,
        DeletedIds: kind == PreviewKind.Delete ? [id] : null);

}
