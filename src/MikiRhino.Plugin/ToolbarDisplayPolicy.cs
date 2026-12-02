namespace MikiRhino.Plugin;

internal static class ToolbarDisplayPolicy
{
    internal static bool TryShow(Func<bool?> showGroup, Func<bool> hasToolbar, Func<string, bool, bool> runScript)
    {
        var visible = showGroup();
        // Only a missing group uses commands; an existing group's visibility remains authoritative.
        if (visible.HasValue) return visible.Value;
        if (!hasToolbar()) return false;

        return runScript("_-ShowToolbar \"MikiRhino\"", false);
    }
}
