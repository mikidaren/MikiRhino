using MikiRhino.Tools.Ifc.Engines;
using MikiRhino.Tools.Ifc.Models;

namespace MikiRhino.Tools.Ifc.Tests;

public sealed class IfcExportGuardTests
{
    private const string Ifc = "ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('IFC4'));\nENDSEC;\nDATA;\n#1=IFCPROJECT('fixture',$,'project',$,$,$,$,$,$);\nENDSEC;\nEND-ISO-10303-21;\n";
    [Theory]
    [InlineData("relative.ifc")]
    [InlineData("../escape.ifc")]
    [InlineData("//server/export.ifc")]
    [InlineData("\\\\server\\export.ifc")]
    public void RejectsRelativeOrNetworkPaths(string path) => Assert.Throws<InvalidOperationException>(() => IfcExportGuard.ValidatePath(path));

    [Fact]
    public void IsolatedArgumentsUseIndividualTokensAndNoShell()
    {
        using var fixture = new RuntimeFixture();
        var plan = Plan(fixture, "output with space.ifc");
        Assert.Equal(new[] { "-I", "-S", "-B" }, plan.PythonArguments.Take(3));
        Assert.Contains(plan.ProjectJsonPath, plan.PythonArguments);
        Assert.Contains(plan.TemporaryIfcPath, plan.PythonArguments);
        Assert.DoesNotContain(plan.OutputIfcPath, plan.PythonArguments);
    }

    [Fact]
    public void RejectsNonIfcAndExistingDestinationWithoutPermission()
    {
        using var fixture = new RuntimeFixture();
        Assert.Throws<InvalidOperationException>(() => Plan(fixture, "bad.txt"));
        File.WriteAllText(Path.Combine(fixture.WorkDirectory, "exists.ifc"), "old");
        Assert.Throws<InvalidOperationException>(() => Plan(fixture, "exists.ifc"));
        Assert.NotNull(Plan(fixture, "exists.ifc", true).ExistingSha256);
    }

    [Fact]
    public void PublishesVerifiedIfcAndBlocksDestinationRace()
    {
        using var fixture = new RuntimeFixture();
        var plan = Plan(fixture, "new.ifc");
        File.WriteAllText(plan.TemporaryIfcPath, Ifc);
        var result = IfcExportGuard.Publish(plan, IfcExportGuard.HashFile(plan.TemporaryIfcPath)!);
        Assert.True(result.Bytes > 100); Assert.False(result.CadUndoable);
        Assert.Equal(Ifc, File.ReadAllText(result.Path));
        var racing = Plan(fixture, "racing.ifc");
        File.WriteAllText(racing.TemporaryIfcPath, Ifc);
        File.WriteAllText(racing.OutputIfcPath, "concurrent content");
        Assert.Throws<InvalidOperationException>(() => IfcExportGuard.Publish(racing, IfcExportGuard.HashFile(racing.TemporaryIfcPath)!));
        Assert.Equal("concurrent content", File.ReadAllText(racing.OutputIfcPath));
    }

    [Fact]
    public void ApprovedOverwriteIsBoundToOriginalBytesAndCancellationPreservesOriginal()
    {
        using var fixture = new RuntimeFixture();
        var path = Path.Combine(fixture.WorkDirectory, "old.ifc");
        File.WriteAllText(path, "original");
        var plan = Plan(fixture, "old.ifc", true);
        File.WriteAllText(plan.TemporaryIfcPath, Ifc);
        Assert.Throws<OperationCanceledException>(() => IfcExportGuard.Publish(plan, IfcExportGuard.HashFile(plan.TemporaryIfcPath)!, new CancellationToken(true)));
        Assert.Equal("original", File.ReadAllText(path));
        File.WriteAllText(path, "replaced since approval");
        Assert.Throws<InvalidOperationException>(() => IfcExportGuard.Publish(plan, IfcExportGuard.HashFile(plan.TemporaryIfcPath)!));
        Assert.Equal("replaced since approval", File.ReadAllText(path));
    }

    [Fact]
    public void RejectsEmptyOrNonIfcWorkerOutput()
    {
        using var fixture = new RuntimeFixture();
        var plan = Plan(fixture, "invalid.ifc");
        File.WriteAllText(plan.TemporaryIfcPath, new string('x', 200));
        Assert.Throws<InvalidOperationException>(() => IfcExportGuard.Publish(plan, IfcExportGuard.HashFile(plan.TemporaryIfcPath)!));
        Assert.False(File.Exists(plan.OutputIfcPath));
    }

    [Fact]
    public void RejectsStagedIfcChangedAfterReadback()
    {
        using var fixture = new RuntimeFixture();
        var plan = Plan(fixture, "changed.ifc");
        File.WriteAllText(plan.TemporaryIfcPath, Ifc);
        var verified = IfcExportGuard.HashFile(plan.TemporaryIfcPath)!;
        File.AppendAllText(plan.TemporaryIfcPath, "changed");
        Assert.Throws<InvalidOperationException>(() => IfcExportGuard.Publish(plan, verified));
        Assert.False(File.Exists(plan.OutputIfcPath));
    }

    private static IfcExportPlan Plan(RuntimeFixture fixture, string name, bool overwrite = false)
    {
        var runtime = IfcProvenanceValidator.Validate(fixture.Root);
        var input = Path.Combine(fixture.WorkDirectory, "input.json");
        var worker = Path.Combine(fixture.WorkDirectory, "worker.py");
        File.WriteAllText(input, "{}"); File.WriteAllText(worker, "# fixture only");
        return IfcExportGuard.CreatePlan(runtime, Path.Combine(fixture.WorkDirectory, name), input, worker, overwrite);
    }
}
