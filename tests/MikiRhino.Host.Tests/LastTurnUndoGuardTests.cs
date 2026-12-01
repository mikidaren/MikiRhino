using MikiRhino.Host.Abstractions;

namespace MikiRhino.Host.Tests;

public sealed class LastTurnUndoGuardTests
{
    private static LastTurnUndoGuard Turn(params uint[] records)
    {
        var guard = new LastTurnUndoGuard(); guard.Begin(7);
        foreach (var record in records) { guard.ObserveRecordEnded(record); guard.RecordCommitted(7, record, changed: true); }
        guard.Complete(true, 100); return guard;
    }

    [Fact]
    public void UndoesAllActualBatchesInReverseOrderAndCannotReachAnEarlierTurn()
    {
        var guard = Turn(11, 17, 22); var observed = new List<uint>();
        Assert.True(guard.CanUndo(7, 0, 100, true));
        Assert.Equal(3, guard.Undo(7, 0, 100, true, serial => { observed.Add(serial); return true; }));
        Assert.Equal([22u, 17u, 11u], observed);
        Assert.Equal(0, guard.Undo(7, 0, 100, true, _ => throw new Exception("Earlier turn must not be touched")));
    }

    [Theory]
    [InlineData(8, 0, 100, true)]
    [InlineData(7, 1, 100, true)]
    [InlineData(7, 0, 101, true)]
    [InlineData(7, 0, 100, false)]
    public void ChangedDocumentRecordingStateOrNewRecordPreventsAnyUndo(uint document, uint current, uint next, bool enabled)
    {
        var guard = Turn(11);
        Assert.Equal(0, guard.Undo(document, current, next, enabled, _ => throw new Exception("Must not undo")));
    }

    [Theory]
    [InlineData("manual edit")]
    [InlineData("manual Undo")]
    [InlineData("manual Redo")]
    [InlineData("purged record")]
    [InlineData("external document history")]
    public void ExternalHistoryAndMutationEventsPermanentlyInvalidateReceipts(string reason)
    {
        Assert.NotEmpty(reason); var guard = Turn(11); guard.Invalidate();
        guard.ObserveRecordEnded(11); // Undo/redo back to the same serial cannot re-enable it.
        Assert.False(guard.CanUndo(7, 0, 100, true));
    }

    [Fact]
    public void MissingOrMismatchedNativeEndEventCannotCertifyLatestRecord()
    {
        var guard = new LastTurnUndoGuard(); guard.Begin(7);
        guard.ObserveRecordEnded(18); guard.RecordCommitted(7, 17, true); guard.Complete(true, 100);
        Assert.False(guard.CanUndo(7, 0, 100, true));
    }

    [Fact]
    public void NoChangeOrInterruptedOrNewReadOnlyTurnCannotUndoPriorGeometry()
    {
        var guard = Turn(11); guard.Complete(false, 100); Assert.False(guard.CanUndo(7, 0, 100, true));
        guard = Turn(11); guard.Begin(7); guard.Complete(true, 100); Assert.False(guard.CanUndo(7, 0, 100, true));
        guard.Begin(7); guard.ObserveRecordEnded(12); guard.RecordCommitted(7, 12, false); guard.Complete(true, 100);
        Assert.False(guard.CanUndo(7, 0, 100, true));
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, -2)]
    [InlineData(2, -3)]
    public void PartialFailureStopsBeforeAnyEarlierRecordAndDisablesRetry(int succeed, int result)
    {
        var guard = Turn(11, 17, 22); var attempted = new List<uint>();
        Assert.Equal(result, guard.Undo(7, 0, 100, true, serial => { attempted.Add(serial); return attempted.Count <= succeed; }));
        Assert.Equal(succeed + 1, attempted.Count); Assert.False(guard.CanUndo(7, 0, 100, true));
    }

    [Fact]
    public void InvalidatedFinalBatchIsReportedIncompleteAndExceptionsNeverPermitRetry()
    {
        var guard = Turn(11);
        Assert.Equal(-2, guard.Undo(7, 0, 100, true, _ => { guard.Invalidate(); return true; }));
        guard = Turn(11);
        Assert.Throws<InvalidOperationException>(() => guard.Undo(7, 0, 100, true, _ => throw new InvalidOperationException()));
        Assert.False(guard.CanUndo(7, 0, 100, true));
    }

    [Fact]
    public void UnexpectedHistoryChangeDuringUndoStopsRemainingBatches()
    {
        var guard = Turn(11, 17); var count = 0;
        Assert.Equal(-2, guard.Undo(7, 0, 100, true, _ => { count++; guard.Invalidate(); return true; }));
        Assert.Equal(1, count);
    }
}
