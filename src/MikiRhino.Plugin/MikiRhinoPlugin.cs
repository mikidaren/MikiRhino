using System.Runtime.InteropServices;
using MikiRhino.Plugin.UI;
using Rhino.PlugIns;
using Rhino.UI;

namespace MikiRhino.Plugin;

[Guid("035f2638-af14-4e9b-a9aa-ab533d43973f")]
public sealed class MikiRhinoPlugin : PlugIn
{
    protected override LoadReturnCode OnLoad(ref string errorMessage)
    {
        Panels.RegisterPanel(this, typeof(MikiRhinoPanel), PluginI18n.Text("panel.title"), null);
        return LoadReturnCode.Success;
    }
}
