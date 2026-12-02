using System.Runtime.InteropServices;
using Rhino;
using Rhino.Commands;

namespace MikiRhino.Plugin.Commands;

[Guid("cbf0bb9a-e97a-47e6-b56c-6ca482b1285b")]
[CommandStyle(Style.ScriptRunner)]
public sealed class MikiRhinoToolbarCommand : Command
{
    public override string EnglishName => "MikiRhinoToolbar";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode) =>
        MikiToolbarBootstrap.Show() ? Result.Success : Result.Failure;
}
