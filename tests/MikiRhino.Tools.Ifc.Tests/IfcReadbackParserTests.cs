using System.Text.Json;
using MikiRhino.Tools.Ifc.Engines;

namespace MikiRhino.Tools.Ifc.Tests;

public sealed class IfcReadbackParserTests
{
    [Fact]
    public void ParsesVerifiedIfc4SemanticAndGeometryCounts()
    {
        var result = IfcReadbackParser.Parse(JsonSerializer.Serialize(new { success = true, schema = "IFC4",
            geometryVerified = true, entityCounts = new { IfcProject = 1, IfcWall = 4 }, errors = Array.Empty<string>(), projectSha256 = new string('A', 64), ifcSha256 = new string('B', 64) }));
        Assert.True(result.Success); Assert.True(result.GeometryVerified); Assert.Equal(4, result.EntityCounts["IfcWall"]);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("{\"success\":true,\"geometryVerified\":false,\"entityCounts\":{},\"errors\":[]}")]
    public void MalformedOrUnverifiedReadbacksFailClosed(string json) => Assert.False(IfcReadbackParser.Parse(json).Success);

    [Fact]
    public void WorkerErrorsNeverExposeHostPathsOrArbitraryOutput()
    {
        var result = IfcReadbackParser.Parse("""
            {"success":false,"geometryVerified":false,"projectSha256":"/private/project","ifcSha256":"/private/output","entityCounts":{},"errors":["C:\\Users\\private\\secret.ifc","ifc.geometryFailed","/home/private/key"]}
            """);
        Assert.False(result.Success);
        Assert.Equal(new[] { "ifc.workerFailed", "ifc.geometryFailed" }, result.Errors);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(result));
    }

    [Fact]
    public void ExportIsExplicitlyApprovedEvenThoughItDoesNotModifyGeometry()
    {
        var tool = IfcToolDefinitions.ForLocale().Single();
        Assert.True(tool.ReadOnly); Assert.True(tool.Destructive); Assert.Equal("openbim_export_ifc", tool.Name);
        Assert.NotEqual(tool.Description, IfcToolDefinitions.ForLocale("zh-CN").Single().Description);
    }
}
