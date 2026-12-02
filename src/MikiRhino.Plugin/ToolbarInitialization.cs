using MikiRhino.Core.Configuration;

namespace MikiRhino.Plugin;

internal static class ToolbarInitialization
{
    internal static async Task<bool> TryInitializeAsync(SettingsStore store, WorkspaceSettings settings, Func<bool> showToolbar)
    {
        try
        {
            if (settings.ToolbarInitialized) return true;
            if (!showToolbar()) return false;
            await store.MarkToolbarInitializedAsync().ConfigureAwait(false);
            return true;
        }
        catch (Exception) { return false; }
    }
}
