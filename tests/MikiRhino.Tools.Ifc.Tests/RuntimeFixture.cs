using System.Security.Cryptography;
using System.Text.Json;
using MikiRhino.Tools.Ifc.Engines;
using MikiRhino.Tools.Ifc.Models;

namespace MikiRhino.Tools.Ifc.Tests;

internal sealed class RuntimeFixture : IDisposable
{
    public string Workspace { get; } = Path.Combine(Path.GetTempPath(), "miki-ifc-tests-" + Guid.NewGuid().ToString("N"));
    public string Root => Path.Combine(Workspace, "runtime");
    public string WorkDirectory => Workspace;
    public IfcRuntimeManifest Manifest { get; set; }
    public RuntimeFixture()
    {
        Directory.CreateDirectory(Path.Combine(Root, "Lib", "site-packages", "ifcopenshell"));
        File.WriteAllText(Path.Combine(Root, "python.exe"), "fixture interpreter bytes; never executed");
        File.WriteAllText(Path.Combine(Root, "Lib", "site-packages", "ifcopenshell", "__init__.py"), "# verified fixture");
        Manifest = new(1, "test-only", IfcProvenanceValidator.LicenseProfile,
            [Entry("python.exe", "PSF-2.0"), Entry("Lib/site-packages/ifcopenshell/__init__.py", "LGPL-3.0-or-later")], ["cgal", "manifold"], GeometryKernels: ["opencascade"]);
        Save();
    }
    public IfcRuntimeFile Entry(string relative, string license = "MIT")
    {
        var bytes = File.ReadAllBytes(Path.Combine(Root, relative));
        return new(relative, Convert.ToHexString(SHA256.HashData(bytes)), bytes.Length, license);
    }
    public void Save() => File.WriteAllText(Path.Combine(Root, "runtime-manifest.json"),
        JsonSerializer.Serialize(Manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    public void Dispose() => Directory.Delete(Workspace, true);
}
