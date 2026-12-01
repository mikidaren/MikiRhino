using MikiRhino.Tools.Ifc.Engines;

namespace MikiRhino.Tools.Ifc.Tests;

public sealed class IfcProvenanceValidatorTests
{
    [Fact]
    public void ValidatesEveryFileWithRealDigestAndExactProfile()
    {
        using var fixture = new RuntimeFixture();
        var result = IfcProvenanceValidator.Validate(fixture.Root);
        Assert.True(result.Available);
        Assert.True(result.Validated);
        Assert.Equal(Path.Combine(fixture.Root, "python.exe"), result.PythonExePath);
        Assert.Equal(64, result.ManifestSha256!.Length);
    }

    [Fact]
    public void TamperingOrUnlistedFilesInvalidateRuntime()
    {
        using var fixture = new RuntimeFixture();
        File.AppendAllText(Path.Combine(fixture.Root, "python.exe"), "tampered");
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
        fixture.Manifest = fixture.Manifest with { Files = [fixture.Entry("python.exe"), fixture.Manifest.Files[1]] };
        fixture.Save();
        Assert.True(IfcProvenanceValidator.Validate(fixture.Root).Validated);
        File.WriteAllText(Path.Combine(fixture.Root, "extra.dll"), "unlisted");
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
    }

    [Theory]
    [InlineData("../escape.py")]
    [InlineData("/escape.py")]
    [InlineData("C:/escape.py")]
    [InlineData("Lib\\escape.py")]
    [InlineData("Lib//escape.py")]
    [InlineData("Lib/../escape.py")]
    [InlineData("Lib/CON.py")]
    [InlineData(null)]
    public void RejectsManifestPathTraversalAndMalformedEntries(string? path)
    {
        using var fixture = new RuntimeFixture();
        fixture.Manifest = fixture.Manifest with { Files = [fixture.Manifest.Files[0] with { RelativePath = path! }] };
        fixture.Save();
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
    }

    [Theory]
    [InlineData("cgal.dll", "MIT")]
    [InlineData("MANIFOLD.pyd", "MIT")]
    [InlineData("extra.dll", "GPL-3.0-only")]
    [InlineData("extra.dll", "AGPL-3.0-only")]
    [InlineData("extra.dll", "Unknown")]
    public void RejectsForbiddenModulesAndUnapprovedLicenseDeclarations(string name, string license)
    {
        using var fixture = new RuntimeFixture();
        File.WriteAllText(Path.Combine(fixture.Root, name), "library");
        fixture.Manifest = fixture.Manifest with { Files = [.. fixture.Manifest.Files, fixture.Entry(name, license)] };
        fixture.Save();
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
    }

    [Fact]
    public void RejectsGplProfileMissingForbiddenListAndDuplicateCaseAlias()
    {
        using var fixture = new RuntimeFixture();
        var valid = fixture.Manifest;
        fixture.Manifest = valid with { LicenseProfile = "GPL" }; fixture.Save();
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
        fixture.Manifest = valid with { ForbiddenModules = [] }; fixture.Save();
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
        fixture.Manifest = valid with { GeometryKernels = ["opencascade", "cgal"] }; fixture.Save();
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
        fixture.Manifest = valid with { Files = [.. valid.Files, valid.Files[0] with { RelativePath = "PYTHON.EXE" }] }; fixture.Save();
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
    }

    [Fact]
    public void RequiresAnExplicitByteCountEvenForEmptyFiles()
    {
        using var fixture = new RuntimeFixture();
        File.WriteAllBytes(Path.Combine(fixture.Root, "empty.py"), []);
        fixture.Manifest = fixture.Manifest with { Files = [.. fixture.Manifest.Files, fixture.Entry("empty.py")] };
        fixture.Save();
        var path = Path.Combine(fixture.Root, "runtime-manifest.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"bytes\":0,", ""));
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
    }

    [Fact]
    public void MissingRuntimeIsUnavailableAndDiagnosticDoesNotExposePaths()
    {
        var status = IfcProvenanceValidator.Validate(Path.Combine(Path.GetTempPath(), "private-account-" + Guid.NewGuid()));
        Assert.False(status.Available); Assert.False(status.Validated); Assert.Null(status.RuntimeRoot);
        Assert.Equal("ifc.runtimeMissing", status.DiagnosticKey);
    }

    [Fact]
    public void RejectsSymlinkRuntimeFile()
    {
        using var fixture = new RuntimeFixture();
        File.CreateSymbolicLink(Path.Combine(fixture.Root, "link.py"), Path.Combine(fixture.Root, "python.exe"));
        fixture.Manifest = fixture.Manifest with { Files = [.. fixture.Manifest.Files, fixture.Entry("link.py")] };
        fixture.Save();
        Assert.False(IfcProvenanceValidator.Validate(fixture.Root).Validated);
    }
}
