using System.Runtime.InteropServices;
using MikiRhino.Plugin.UI;
using Rhino;
using Rhino.Commands;
using Rhino.UI;

namespace MikiRhino.Plugin.Commands;

[Guid("043bd6e0-4388-4f86-b970-850ebf3b5a49")]
public sealed class MikiRhinoCommand : Command
{
    public override string EnglishName => "MikiRhino";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        if (Panels.IsPanelVisible(typeof(MikiRhinoPanel))) Panels.ClosePanel(typeof(MikiRhinoPanel));
        else Panels.OpenPanel(typeof(MikiRhinoPanel));
        return Result.Success;
    }
}
