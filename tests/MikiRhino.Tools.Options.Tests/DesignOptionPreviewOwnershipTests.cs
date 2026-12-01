using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Options.Engines;

namespace MikiRhino.Tools.Options.Tests;

public sealed class DesignOptionPreviewOwnershipTests
{
    [Theory]
    [InlineData("replace")] [InlineData("clear")] [InlineData("highlight")]
    public void CompetingConduitOperationsRevokeOptionPreviewWithoutDocumentMutation(string competing)
    {
        var preview = new PreviewState(); var ownership = new DesignOptionPreviewOwnership();
        var store = DesignOptionStoreTests.Store();
        preview.SetPreview([new(Guid.NewGuid(), PreviewKind.Add)]);
        store.Preview("set-1", "option-B", DesignOptionStoreTests.Binding);
        ownership.Capture("set-1", "option-B", preview.GeometryRevision);
        Assert.True(ownership.Matches("set-1", "option-B", preview.GeometryRevision, true));
        if (competing == "clear") preview.Clear();
        else if (competing == "highlight") preview.Highlight(Guid.NewGuid());
        else preview.SetPreview([new(Guid.NewGuid(), PreviewKind.Modify)]);
        Assert.False(ownership.Matches("set-1", "option-B", preview.GeometryRevision, true));
        // Source hash is unchanged, yet the UI must require a new visible preview before commit.
        store.ClearPreview("set-1"); Assert.Null(store.Get("set-1").ActiveOptionId);
        Assert.Throws<InvalidOperationException>(() => store.Commit("set-1", "option-B", DesignOptionStoreTests.Binding));
        preview.SetPreview([new(Guid.NewGuid(), PreviewKind.Add)]);
        store.Preview("set-1", "option-B", DesignOptionStoreTests.Binding); ownership.Capture("set-1", "option-B", preview.GeometryRevision);
        Assert.True(ownership.Matches("set-1", "option-B", preview.GeometryRevision, true));
    }

    [Fact]
    public void InvalidCandidatesDoNotReplaceOwnershipButVisibilityAndClearStillRevokeIt()
    {
        var preview = new PreviewState(); var ownership = new DesignOptionPreviewOwnership();
        preview.SetPreview([new(Guid.NewGuid(), PreviewKind.Add)]); var revision = preview.GeometryRevision;
        ownership.Capture("set-1", "option-B", revision);
        Assert.Throws<InvalidOperationException>(() => preview.SetPreview([new(Guid.Empty, PreviewKind.Add)]));
        Assert.Equal(revision, preview.GeometryRevision); Assert.True(ownership.Matches("set-1", "option-B", revision, true));
        Assert.False(ownership.Matches("set-1", "option-B", revision, false));
        Assert.False(ownership.Matches("set-1", "option-A", revision, true));
        ownership.Clear(); Assert.False(ownership.Matches("set-1", "option-B", revision, true));
    }
}
