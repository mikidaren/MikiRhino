using MikiRhino.Tools.Grasshopper.Engines;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhComponentCatalogTests
{
    [Fact]
    public void EveryNativeTypeAndPortHasAnIdentifiableSource()
    {
        var all = GhComponentCatalog.Standard.Components.Values.ToArray();
        Assert.True(all.Length >= 75);
        Assert.Equal(all.Length, all.DistinctBy(c => c.CanonicalName).Count());
        Assert.Equal(all.Length, all.DistinctBy(c => c.TypeGuid).Count());
        foreach (var component in all)
        {
            Assert.NotEqual(Guid.Empty, component.TypeGuid);
            Assert.True(component.Width > 0 && component.Height > 0);
            Assert.NotEmpty(component.Name);
            var source = Assert.IsType<GhComponentSource>(component.Source);
            Assert.NotEmpty(source.Rhino8Class); Assert.NotEmpty(source.Rhino9Class); Assert.NotEmpty(source.Assembly);
            Assert.Equal("8.21.25188.17001", source.Rhino8Version);
            Assert.Equal("9.0.26300.9401", source.Rhino9Version);
            var ports = component.Inputs.Concat(component.Outputs).ToArray();
            Assert.NotEmpty(ports);
            foreach (var port in ports)
            {
                Assert.False(string.IsNullOrWhiteSpace(port.PortName)); Assert.False(string.IsNullOrWhiteSpace(port.ValueType));
                Assert.True(Enum.IsDefined(port.Access));
                if (component.IsStandalone || component.CanonicalName == "Python3Script") Assert.Null(port.Registration);
                else { Assert.NotEmpty(port.Registration!.Rhino8); Assert.NotEmpty(port.Registration.Rhino9); }
            }
            if (ports.Any(p => p.ArchiveTypeId.HasValue))
                Assert.All(ports, p => Assert.True(p.ArchiveTypeId.HasValue && p.ArchiveTypeId != Guid.Empty));
        }
        var counts = all.GroupBy(c => c.Source!.Family).ToDictionary(g => g.Key, g => g.Count());
        Assert.True(counts["Curves"] >= 15); Assert.True(counts["Surfaces"] >= 16); Assert.True(counts["Transforms"] >= 6);
        Assert.True(counts["ListsAndTrees"] >= 12); Assert.True(counts["MathAndDisplay"] >= 18);
    }
    [Theory]
    [InlineData("BoundarySurfaces", "Surfaces", false, "Brep", "Surface", "Surface")]
    [InlineData("Extrude", "Extrusion", false, "Surface", "Geometry", "Geometry")]
    [InlineData("Rotate", "Angle", true, "Number", "Angle", "Angle")]
    [InlineData("Rectangle", "Rectangle", false, "Rectangle", "Generic", "Geometry")]
    [InlineData("Loft", "Options", true, "LoftOptions", "Param_LoftOptions", "Param_LoftOptions")]
    public void RecipeCompatibilityAndNativeRegistrationAreIndependent(string name, string portName, bool input,
        string recipeType, string rhino8, string rhino9)
    {
        var component = GhComponentCatalog.Standard.Components[name];
        var port = (input ? component.Inputs : component.Outputs).Single(p => p.PortName == portName);
        Assert.Equal(recipeType, port.ValueType);
        Assert.Equal(rhino8, port.Registration!.Rhino8);
        Assert.Equal(rhino9, port.Registration.Rhino9);
    }

    [Theory]
    [InlineData("Interpolate", "2b2a4145-3dff-41d4-a8de-1ea9d29eef33", "Vertices", GhPortAccess.List)]
    [InlineData("Pipe", "c277f778-6fdf-4890-8f78-347efb23c406", "Caps", GhPortAccess.Item)]
    [InlineData("Addition", "a0d62394-a118-422d-abb3-6af115c75b25", "A", GhPortAccess.Item)]
    [InlineData("Rotate", "b7798b74-037e-4f0c-8ac7-dc1043d093e0", "Angle", GhPortAccess.Item)]
    [InlineData("Entwine", "c9785b8e-2f30-4f90-8ee3-cca710f82402", "Branch {0;0}", GhPortAccess.Tree)]
    public void RepresentativePortsMatchPinnedNativeRegistration(string name, string id, string port, GhPortAccess access)
    {
        var component = GhComponentCatalog.Standard.Components[name];
        Assert.Equal(Guid.Parse(id), component.TypeGuid);
        Assert.Contains(component.Inputs, p => p.PortName == port && p.Access == access);
    }
}
