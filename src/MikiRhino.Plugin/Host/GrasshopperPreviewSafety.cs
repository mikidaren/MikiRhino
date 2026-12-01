using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Plugin.Host;

internal static class GrasshopperPreviewSafety
{
    internal static void RequireRestorable(IEnumerable<object> objects, string locale)
    {
        foreach (var obj in objects)
        {
            // GH_DataRecorder appends to a private tree which neither Write nor generic Undo
            // serializes. Even a paused recorder can trim its history or consume skip state.
            // Clusters can hide these objects in protected nested documents. Do not evaluate
            // either kind through a preview path that cannot restore that private state.
            if (IsType(obj, "Grasshopper.Kernel.Special.GH_DataRecorder") ||
                IsType(obj, "Grasshopper.Kernel.Special.GH_Cluster"))
                throw GhI18n.Error("gh.unsupportedApi", locale);
        }
    }

    private static bool IsType(object obj, string name)
    {
        for (var type = obj.GetType(); type is not null; type = type.BaseType)
            if (type.FullName == name) return true;
        return false;
    }
}
