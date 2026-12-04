using MikiRhino.Tools.Project.Models;
using MikiRhino.Tools.Project.Engines;

namespace MikiRhino.Tools.Project.Tests;

public sealed class RenderPresetCatalogTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private static RenderCapturePlan Plan => new(".", "scene", 64, 4096, false, ["active", "iso-ne"]);
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public void IncludesEveryRequiredStyleAndCamera()
    {
        Assert.Equal(["clay","arctic","diagram-pen","shaded","rendered"], RenderPresetCatalog.Styles.Select(p => p.Id));
        Assert.Equal(["iso-ne","iso-sw","eye-level","top-plan","elevation-n","elevation-s","elevation-e","elevation-w"],
            RenderPresetCatalog.Cameras.Select(c => c.Id));
        Assert.All(RenderPresetCatalog.Cameras, c => Assert.True(c.X != 0 || c.Y != 0 || c.Z != 0));
    }

    [Theory]
    [InlineData(63, 64)]
    [InlineData(64, 4097)]
    public void RejectsOutOfRangeCapture(int width, int height) =>
        Assert.Throws<InvalidDataException>(() => RenderPresetCatalog.OutputPaths(root, Plan with { Width = width, Height = height }));

    [Fact]
    public void RequiresOverwriteAndRejectsDuplicateOrEscapingDestinations()
    {
        var paths = RenderPresetCatalog.OutputPaths(root, Plan);
        File.WriteAllText(paths[1], "previous image");
        Assert.Throws<IOException>(() => RenderPresetCatalog.OutputPaths(root, Plan));
        Assert.Equal(paths, RenderPresetCatalog.OutputPaths(root, Plan with { Overwrite = true }));
        Assert.Throws<InvalidDataException>(() => RenderPresetCatalog.OutputPaths(root, Plan with { OutputDirectory = "../out" }));
        Assert.Throws<InvalidDataException>(() => RenderPresetCatalog.OutputPaths(root, Plan with { Views = ["Front", "front"] }));
        Assert.Throws<InvalidDataException>(() => RenderPresetCatalog.OutputPaths(root, Plan with { FilePrefix = "../unsafe" }));
    }

    [Fact]
    public void FilesystemMutationsRequireUnbypassableApprovalAndRenderSkillShips()
    {
        var descriptors = ProjectAndRenderToolDefinitions.ForLocale().ToDictionary(t => t.Name);
        Assert.True(descriptors["project_link_files"].Destructive);
        Assert.True(descriptors["render_capture_views"].Destructive);
        Assert.True(descriptors["project_query_linked_files"].ReadOnly);
        Assert.False(descriptors["render_apply_viewport_style"].ReadOnly);
        Assert.False(descriptors["render_assign_pbr_material"].ReadOnly);
        Assert.False(descriptors["render_assign_pbr_material"].Destructive);
        Assert.All(ProjectAndRenderToolDefinitions.ForLocale("zh-CN"), d => Assert.NotEqual(descriptors[d.Name].Description, d.Description));
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "MikiRhino.sln"))) root = root.Parent;
        Assert.Contains("slashCommand: /render", File.ReadAllText(Path.Combine(root!.FullName, "skills/builtin/render/SKILL.md")));
    }
}
