using System.Globalization;
using MikiRhino.Tools.Grasshopper.Engines;

namespace MikiRhino.Plugin.Host;

/// <summary>Bind every synthesized live Python script to its original Rhino document on every solve.</summary>
internal static class GrasshopperGraphScriptBinding
{
    internal static string Bind(string prepared, uint expectedSerial)
    {
        var serial = expectedSerial.ToString(CultureInfo.InvariantCulture);
        var binding = $"import Rhino as _miki_rhino\n__rhino_doc__ = _miki_rhino.RhinoDoc.FromRuntimeSerialNumber({serial})\n" +
            $"if __rhino_doc__ is None or ghenv.Component.OnPingDocument().RhinoDocument is None or ghenv.Component.OnPingDocument().RhinoDocument.RuntimeSerialNumber != {serial}:\n" +
            "    raise RuntimeError('gh.documentChanged')\n";
        return GhPythonSource.Bind(prepared, binding);
    }
}
