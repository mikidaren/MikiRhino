using System.Drawing;

namespace MikiRhino.Plugin.UI;

internal static class PluginIcons
{
    internal static Icon? LoadPanelIcon()
    {
        try
        {
            using var stream = typeof(PluginIcons).Assembly.GetManifestResourceStream(
                "MikiRhino.Plugin.Resources.Icons.miki-panel.ico");
            if (stream is null) return null;
            using var icon = new Icon(stream);
            return (Icon)icon.Clone();
        }
        catch (Exception)
        {
            // A missing or damaged cosmetic resource must not prevent the panel from registering.
            return null;
        }
    }
}
