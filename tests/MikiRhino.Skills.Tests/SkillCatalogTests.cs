using System.Text.Json;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Tests;

public sealed class SkillCatalogTests
{
    [Fact]
    public void ResolvesCommandsCaseInsensitivelyAndPreservesStructuredAndNaturalArguments()
    {
        using var fixture = new SkillTestDirectory();
        fixture.Write("builtin", "sync", "cad-sync", "/sync");
        fixture.Write("builtin", "drawing", "drawing-pack", "/drawing");
        var catalog = new SkillCatalog(new SkillLoader().Load(fixture.Root("builtin")).Skills);
        var invocation = Assert.IsType<SkillInvocation>(catalog.ResolveSlashInvocation("  /SYNC mode=audit"));
        Assert.Equal("cad-sync", invocation.Skill.Id);
        Assert.Equal("mode=audit", invocation.ArgumentText);
        Assert.Equal("audit", invocation.Arguments["mode"]);
        var drawing = Assert.IsType<SkillInvocation>(catalog.ResolveSlashInvocation("/DRAWING"));
        Assert.Empty(drawing.Arguments);
        Assert.Empty(drawing.ArgumentText);
        Assert.Equal("/drawing", catalog.GetBySlashCommand("/DRAWING")?.SlashCommand);
        Assert.Null(catalog.ResolveSlashInvocation("ordinary message"));
        Assert.Null(catalog.ResolveSlashInvocation("/unknown"));
        var natural = Assert.IsType<SkillInvocation>(catalog.ResolveSlashInvocation("/sync inspect all exterior layers"));
        Assert.Equal("inspect all exterior layers", natural.ArgumentText);
        Assert.Empty(natural.Arguments);
        var quoted = Assert.IsType<SkillInvocation>(catalog.ResolveSlashInvocation("/sync mode=audit title=\"South wing\""));
        Assert.Equal("South wing", quoted.Arguments["title"]);
    }

    [Theory]
    [InlineData("mode=audit mode=normalize")]
    [InlineData("title=\"unterminated")]
    [InlineData("=value")]
    [InlineData("mode=")]
    public void MalformedArgumentsFailWithoutEchoingPrivateInput(string arguments)
    {
        var catalog = new SkillCatalog([Definition()]);
        var error = Assert.Throws<InvalidOperationException>(() => catalog.ResolveSlashInvocation("/sync " + arguments));
        Assert.Equal("skill.invalidInvocation", error.Data["i18nKey"]);
        Assert.DoesNotContain(arguments, error.Message);
    }

    [Fact]
    public void BilingualMetadataSearchAndFallbackRemainLossless()
    {
        var catalog = new SkillCatalog([Definition(), Definition() with {
            Id = "drawing-pack", SlashCommand = "/drawing", Name = "Drawing", NameZh = "", DescriptionZh = "", Tags = ["layout"] }]);
        var english = catalog.ToSlashCommands("en").Single(item => item.Id == "cad-sync");
        var chinese = catalog.ToSlashCommands("zh-CN").Single(item => item.Id == "cad-sync");
        Assert.Equal("Layer sync", english.Name);
        Assert.Equal("图层治理", chinese.Name);
        Assert.Equal("Layer sync", chinese.NameEn);
        Assert.Equal("图层治理", english.NameZh);
        Assert.Equal("Inspect layers.", chinese.DescriptionEn);
        Assert.Equal("检查图层。", english.DescriptionZh);
        Assert.Equal("Drawing", catalog.ToSlashCommands("zh-CN").Single(item => item.Id == "drawing-pack").Name);
        Assert.Equal("cad-sync", Assert.Single(catalog.Search("图层")).Id);
        Assert.Equal("drawing-pack", Assert.Single(catalog.Search("LAYOUT")).Id);
        Assert.Equal(2, catalog.Search("").Count);
    }

    [Fact]
    public void ToolProjectionPreservesFullGuidanceAndSchemaWithoutPublishingLocalPaths()
    {
        var original = Definition();
        var first = "a" + new string('b', 60) + "one";
        var second = "a" + new string('b', 60) + "two";
        var catalog = new SkillCatalog([original,
            original with { Id = first, SlashCommand = "/first" },
            original with { Id = second, SlashCommand = "/second" }]);
        var tools = catalog.ToToolDescriptions();
        Assert.Equal(3, tools.Select(tool => tool.Name).Distinct().Count());
        Assert.All(tools, tool => { Assert.InRange(tool.Name.Length, 1, 64); Assert.Matches("^[a-zA-Z0-9_-]+$", tool.Name); });
        var sync = tools.Single(tool => tool.SkillId == original.Id);
        Assert.Equal("skill_cad_sync", sync.Name);
        Assert.Equal(original.BodyMarkdown, sync.Guidance);
        Assert.Equal("object", sync.Parameters.GetProperty("type").GetString());
        Assert.True(sync.ReadOnly);
        Assert.Equal(SkillExecutionMode.Prompt, sync.ExecutionMode);
        Assert.DoesNotContain(original.RootDirectory, JsonSerializer.Serialize(tools));
    }

    [Fact]
    public void CatalogCopiesMutableInputsAndRejectsConflictingEntries()
    {
        var tags = new List<string> { "cad" };
        var entries = new List<SkillDefinition> { Definition() with { Tags = tags } };
        var catalog = new SkillCatalog(entries);
        tags.Clear();
        entries.Clear();
        Assert.Equal("cad-sync", Assert.Single(catalog.Search("cad")).Id);
        var error = Assert.Throws<InvalidOperationException>(() => new SkillCatalog([Definition(), Definition()]));
        Assert.Equal("skill.invalidCatalog", error.Data["i18nKey"]);
    }

    private static SkillDefinition Definition() => new()
    {
        Id = "cad-sync", Name = "Layer sync", NameZh = "图层治理", Version = "1.0.0", SlashCommand = "/sync",
        Description = "Inspect layers.", DescriptionZh = "检查图层。", RhinoVersions = ["8", "9"], Tags = ["cad"],
        ReadOnly = true, RootDirectory = Path.Combine(Path.GetTempPath(), "miki-catalog-fixture"),
        BodyMarkdown = "# Guidance\nPreserve exact NURBS and perform fresh inspection.\nDo not execute a script during catalog projection.",
        Parameters = JsonSerializer.SerializeToElement(new { type = "object", properties = new { mode = new { type = "string" } } }),
    };
}
