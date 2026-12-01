using MikiRhino.Plugin.Host;

namespace MikiRhino.Host.Tests;

/// <summary>Tests native-operation ordering; the fake does not claim to reproduce Rhino's undo engine.</summary>
public sealed class RhinoUndoRollbackTests
{
    [Fact]
    public void PreviewClosesTheGeneratedModelessRecordThenDiscardsRedoWithoutTouchingEarlierUndo()
    {
        var document = new Document();
        RhinoUndoRollback.Finish(document, discardRedo: true, "en");
        Assert.Equal(new[] { "undo-owned", "end:42", "clear-redo" }, document.Events);
        Assert.Equal(0u, document.CurrentRecord);
        Assert.Equal(new uint[] { 10, 11 }, document.UndoRecords);
        Assert.False(document.CandidateCanRedo);
    }

    [Fact]
    public void OrdinaryRollbackClosesTheGeneratedRecordWithoutChangingItsRedoPolicy()
    {
        var document = new Document();
        RhinoUndoRollback.Finish(document, discardRedo: false, "en");
        Assert.Equal(new[] { "undo-owned", "end:42" }, document.Events);
        Assert.True(document.CandidateCanRedo);
    }

    [Fact]
    public void PreviewAlsoDiscardsRedoWhenUndoDidNotCreateAnAdditionalRecord()
    {
        var document = new Document { GeneratedRecord = 0 };
        RhinoUndoRollback.Finish(document, discardRedo: true, "en");
        Assert.Equal(new[] { "undo-owned", "clear-redo" }, document.Events);
    }

    [Fact]
    public void NeverCallsUndoWhileAnotherRecordIsActive()
    {
        var document = new Document { CurrentRecord = 9 };
        var failure = Assert.Throws<InvalidOperationException>(() => RhinoUndoRollback.Finish(document, true, "en"));
        Assert.Equal("host.undoOwnershipLost", failure.Data["i18nKey"]);
        Assert.Empty(document.Events);
    }

    [Fact]
    public void NeverClosesAnUnexpectedRecordOrClearsItsRedoHistory()
    {
        var document = new Document { GeneratedRecord = 99 };
        var failure = Assert.Throws<InvalidOperationException>(() => RhinoUndoRollback.Finish(document, true, "en"));
        Assert.Equal("host.undoOwnershipLost", failure.Data["i18nKey"]);
        Assert.Equal(new[] { "undo-owned" }, document.Events);
        Assert.Equal(99u, document.CurrentRecord);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedUndoStillClosesItsGeneratedRecordAndDiscardsPreviewRedo(bool throws)
    {
        var document = new Document { UndoSucceeds = false, UndoThrows = throws };
        Assert.Throws<InvalidOperationException>(() => RhinoUndoRollback.Finish(document, true, "en"));
        Assert.Equal(new[] { "undo-owned", "end:42", "clear-redo" }, document.Events);
        Assert.Equal(0u, document.CurrentRecord);
        Assert.False(document.CandidateCanRedo);
    }

    [Fact]
    public void FailedGeneratedRecordClosureIsNotReportedAsACompletedPreviewDiscard()
    {
        var document = new Document { EndSucceeds = false };
        var failure = Assert.Throws<InvalidOperationException>(() => RhinoUndoRollback.Finish(document, true, "en"));
        Assert.Equal("host.undoCleanupFailed", failure.Data["i18nKey"]);
        Assert.Equal(new[] { "undo-owned", "end:42" }, document.Events);
        Assert.Equal(42u, document.CurrentRecord);
    }

    [Fact]
    public void AClosedOrReplacedDocumentStopsHistoryCleanup()
    {
        var document = new Document { LoseDocumentDuringUndo = true };
        Assert.Throws<InvalidOperationException>(() => RhinoUndoRollback.Finish(document, true, "en"));
        Assert.Equal(new[] { "undo-owned" }, document.Events);
    }

    [Fact]
    public void RedoDiscardFailurePropagatesAfterTheGeneratedRecordHasClosed()
    {
        var document = new Document { ClearThrows = true };
        Assert.Throws<InvalidOperationException>(() => RhinoUndoRollback.Finish(document, true, "en"));
        Assert.Equal(0u, document.CurrentRecord);
        Assert.Equal(new[] { "undo-owned", "end:42", "clear-redo" }, document.Events);
    }

    private sealed class Document : IRhinoUndoRollbackDocument
    {
        public uint CurrentRecord { get; set; }
        public uint NextRecord => 42;
        public uint GeneratedRecord { get; init; } = 42;
        public bool UndoSucceeds { get; init; } = true;
        public bool UndoThrows { get; init; }
        public bool EndSucceeds { get; init; } = true;
        public bool ClearThrows { get; init; }
        public bool LoseDocumentDuringUndo { get; init; }
        public bool CandidateCanRedo { get; private set; }
        public List<string> Events { get; } = [];
        public List<uint> UndoRecords { get; } = [10, 11, 41];
        private bool _documentExists = true;

        public void RequireBoundDocument()
        {
            if (!_documentExists) throw new InvalidOperationException("bound document closed");
        }
        public bool Undo()
        {
            Events.Add("undo-owned");
            Assert.Equal(41u, UndoRecords[^1]);
            UndoRecords.RemoveAt(UndoRecords.Count - 1);
            CurrentRecord = GeneratedRecord;
            CandidateCanRedo = true;
            _documentExists = !LoseDocumentDuringUndo;
            if (UndoThrows) throw new InvalidOperationException("native undo failed");
            return UndoSucceeds;
        }
        public bool EndRecord(uint record)
        {
            Events.Add($"end:{record}");
            Assert.Equal(CurrentRecord, record);
            if (EndSucceeds) CurrentRecord = 0;
            return EndSucceeds;
        }
        public void ClearRedoRecords()
        {
            Assert.Equal(0u, CurrentRecord);
            Events.Add("clear-redo");
            if (ClearThrows) throw new InvalidOperationException("native redo discard failed");
            CandidateCanRedo = false;
        }
    }
}
