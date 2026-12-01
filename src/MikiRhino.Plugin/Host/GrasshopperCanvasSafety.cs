using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Plugin.Host;

internal static class GrasshopperTidyGroupOwnership
{
    // GH_Group.Write/Read delegates Description to GH_InstanceDescription. A marker is written only on new groups.
    internal static string Marker(Guid documentId, string stageId) => $"MikiRhino.CanvasTidy/1/{documentId:D}/{stageId}";

    internal static HashSet<T> Recover<T>(Guid documentId, IReadOnlyList<GhStageGroupBounds> stages,
        IReadOnlyDictionary<Guid, T> objects, IEnumerable<T> managedGroups, Func<T, Guid> typeId, Func<T, string> description,
        string locale) where T : class
    {
        var owned = managedGroups.ToHashSet();
        foreach (var stage in stages)
        {
            if (!objects.TryGetValue(stage.InstanceGuid, out var candidate) || owned.Contains(candidate)) continue;
            if (!Matches(documentId, stage, stage.InstanceGuid, typeId(candidate), description(candidate)))
                throw GhI18n.Error("gh.documentChanged", locale);
            owned.Add(candidate);
        }
        return owned;
    }

    internal static bool Matches(Guid documentId, GhStageGroupBounds stage, Guid objectId, Guid typeId, string description) =>
        objectId == stage.InstanceGuid && typeId == GhComponentCatalog.GroupType && description == Marker(documentId, stage.StageId);
}

internal sealed class GrasshopperTidyUndoPublication(Func<int> redoCount, string locale)
{
    private Guid? _attempted;
    internal void RequireEmptyRedo()
    {
        // Both SDKs clear their entire redo stack in PushUndoRecord. Its records cannot be restored through the public API.
        if (redoCount() != 0) throw GhI18n.Error("gh.tidy.redoHistory", locale);
    }

    internal void Publish(Guid id, Func<Guid?> register)
    {
        RequireEmptyRedo();
        if (id == Guid.Empty) throw GhI18n.Error("gh.unsupportedApi", locale);
        // RecordEvent may throw after appending. Only this private GUID can be removed on rollback.
        _attempted = id;
        if (register() != id) throw GhI18n.Error("gh.unsupportedApi", locale);
    }
    internal void Rollback(Action restore, Action<Guid> removeRecord)
    {
        try { restore(); }
        finally { if (_attempted is { } id) removeRecord(id); }
    }
}
