using System.Runtime.InteropServices;
using MikiRhino.Core.Configuration;
using MikiRhino.Plugin.UI;
using MikiRhino.Plugin.Commands;
using Rhino.PlugIns;
using Rhino.UI;

namespace MikiRhino.Plugin;

[Guid("035f2638-af14-4e9b-a9aa-ab533d43973f")]
public sealed class MikiRhinoPlugin : PlugIn
{
    public override PlugInLoadTime LoadTime => PlugInLoadTime.AtStartup;
    protected override LoadReturnCode OnLoad(ref string errorMessage)
    {
        _ = Task.Run(() => MikiConfigurationDirectory.TryEnsureExists()).ContinueWith(
            completed => { _ = completed.Exception; }, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        Panels.RegisterPanel(this, typeof(MikiRhinoPanel), PluginI18n.Text("panel.title"), PluginIcons.LoadPanelIcon());
        NativeMcpServer.Initialize();
        MikiToolbarBootstrap.Initialize();
        return LoadReturnCode.Success;
    }

    protected override void OnShutdown()
    {
        MikiToolbarBootstrap.Shutdown();
        NativeMcpServer.Shutdown();
    }
}
