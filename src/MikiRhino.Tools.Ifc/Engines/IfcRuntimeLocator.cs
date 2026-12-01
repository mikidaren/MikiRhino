namespace MikiRhino.Tools.Ifc.Engines;

public static class IfcRuntimeLocator
{
    public const string OverrideEnvironmentVariable = "MIKIRHINO_IFC_RUNTIME";
    public static string Locate(string? overridePath = null) => Path.GetFullPath(overridePath ??
        Environment.GetEnvironmentVariable(OverrideEnvironmentVariable) ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MikiRhino", "runtimes", "ifc"));
}
