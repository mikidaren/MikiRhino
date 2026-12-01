using System.Runtime.ExceptionServices;

namespace MikiRhino.Plugin.Host;

/// <summary>Public native undo operations needed after closing our marker-owned record.</summary>
internal interface IRhinoUndoRollbackDocument
{
    uint CurrentRecord { get; }
    uint NextRecord { get; }
    void RequireBoundDocument();
    bool Undo();
    bool EndRecord(uint record);
    void ClearRedoRecords();
}

/// <summary>Finishes one rollback; portable tests exercise the same native-call ordering.</summary>
internal static class RhinoUndoRollback
{
    internal static void Finish(IRhinoUndoRollbackDocument document, bool discardRedo, string locale)
    {
        document.RequireBoundDocument();
        if (document.CurrentRecord != 0) throw HostMessages.Error("host.undoOwnershipLost", locale);
        var expectedGeneratedRecord = document.NextRecord;
        if (expectedGeneratedRecord == 0) throw HostMessages.Error("host.undoCleanupFailed", locale);
        Exception? failure = null;
        try
        {
            if (!document.Undo()) failure = HostMessages.Error("host.undoCleanupFailed", locale);
        }
        catch (Exception error) { failure = error; }

        try
        {
            document.RequireBoundDocument();
            // A modeless RhinoDoc.Undo starts a native record of its own. Close only the
            // record whose serial was next immediately before our synchronous Undo call.
            var generatedRecord = document.CurrentRecord;
            if (generatedRecord != 0)
            {
                if (generatedRecord != expectedGeneratedRecord) throw HostMessages.Error("host.undoOwnershipLost", locale);
                if (!document.EndRecord(generatedRecord)) throw HostMessages.Error("host.undoCleanupFailed", locale);
            }
            document.RequireBoundDocument();
            if (document.CurrentRecord != 0) throw HostMessages.Error("host.undoCleanupFailed", locale);
            // Rhino 8 exposes no documented selective Redo removal. Earlier Undo entries
            // remain intact, but retaining an existing Redo queue cannot be promised.
            if (discardRedo) document.ClearRedoRecords();
        }
        catch (Exception cleanup)
        {
            if (failure is null) throw;
            var combined = new AggregateException(HostMessages.Text("host.undoCleanupFailed", locale), failure, cleanup);
            combined.Data["i18nKey"] = "host.undoCleanupFailed";
            throw combined;
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
