using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Tests;

public sealed class PluggableSkillsTests
{
    [Fact]
    public void MetadataDefaultsAndToolListsRemainImmutable()
    {
        var parser = new SkillFrontmatterParser();
        var source = """
            ---
            id: panelize
            name: Facade panels
            version: 1.0.0
            slashCommand: /panelize
            description: Divide the facade.
            rhinoVersions: ["8", "9"]
            category: architecture
            tools: [toolkit_panelize_surface, toolkit_audit_panel_planarity]
            always_on: true
            ---
            Read units and obtain approval before writes.
            """;
        var parsed = parser.Parse(source, Path.GetTempPath());
        Assert.True(parsed.IsValid);
        Assert.Equal("architecture", parsed.Skill!.Category);
        Assert.Equal(new[] { "toolkit_panelize_surface", "toolkit_audit_panel_planarity" }, parsed.Skill.Tools);
        Assert.True(parsed.Skill.AlwaysOn);
        var legacy = parser.Parse(source.Replace("category: architecture\n", "").Replace("tools: [toolkit_panelize_surface, toolkit_audit_panel_planarity]\n", "").Replace("always_on: true\n", ""), Path.GetTempPath());
        Assert.True(legacy.IsValid);
        Assert.Equal("general", legacy.Skill!.Category); Assert.Empty(legacy.Skill.Tools); Assert.False(legacy.Skill.AlwaysOn);
        Assert.False(parser.Parse(source.Replace("always_on: true", "always_on: yes"), Path.GetTempPath()).IsValid);
        var names = new List<string> { "toolkit_panelize_surface" };
        var catalog = new SkillCatalog([Definition("panelize") with { Tools = names }]); names.Clear();
        Assert.Single(catalog.Skills[0].Tools);
    }

    [Fact]
    public void WeightedBilingualSearchMatchesPartialTokensAndExcludesDisabledSkills()
    {
        var exact = Definition("panelize") with { Name = "Facade panels", NameZh = "幕墙分格", Category = "architecture", Tags = ["立面", "surface"] };
        var prose = Definition("reference") with { Description = "Reference material mentioning panelize and facade panels.", Category = "documentation" };
        var catalog = new SkillCatalog([prose, exact, Definition("hidden") with { Name = "panelize" }], ["hidden"]);
        var search = new SkillSearchEngine(catalog);
        Assert.Equal("panelize", search.Search("panelize")[0].Skill.Id);
        Assert.Equal("panelize", Assert.Single(search.Search("立面 分格", "architecture")).Skill.Id);
        Assert.Equal("panelize", Assert.Single(search.Search("立面 absent")).Skill.Id);
        Assert.Empty(search.Search("entirely-unmatched-token"));
        Assert.True(search.Search("立面 分格")[0].Score > search.Search("立面 absent")[0].Score);
        Assert.Equal(new[] { "panelize", "reference" }, search.Search("").Select(match => match.Skill.Id));
        Assert.Equal("reference", Assert.Single(search.Search("panelize", "documentation")).Skill.Id);
        Assert.DoesNotContain(search.Search(""), match => match.Skill.Id == "hidden");
        Assert.Single(search.Search("", limit: 1));
        Assert.Null(catalog.ResolveSlashInvocation("/hidden"));
        Assert.DoesNotContain(catalog.ToToolDescriptions(), tool => tool.SkillId == "hidden");
    }

    [Fact]
    public void ChineseTowerSearchMatchesPrototypeEvenWithAnUnmatchedWord()
    {
        var tower = Definition("twisted-tower") with { Name = "Twisted Tower", NameZh = "扭转与收分塔楼",
            DescriptionZh = "带锚点的椭圆扭转塔楼原型", Tags = ["梦露大厦", "扭转塔楼"] };
        var search = new SkillSearchEngine(new SkillCatalog([tower, Definition("other")]));
        Assert.Equal("twisted-tower", Assert.Single(search.Search("梦露大厦 未命中")).Skill.Id);
        Assert.Equal("twisted-tower", Assert.Single(search.Search("扭转塔楼")).Skill.Id);
    }

    [Fact]
    public void AlwaysOnSkillsStayEnabledAndInstallationLoaderIncludesPacks()
    {
        var pinned = Definition("geometry-audit") with { SlashCommand = "/audit", Category = "core", AlwaysOn = true };
        Assert.True(new SkillCatalog([pinned], [pinned.Id]).IsEnabled(pinned.Id));
        using var fixture = new SkillTestDirectory();
        fixture.Write("install/builtin", "audit", "audit", "/audit");
        fixture.Write("install/parametric", "tower", "tower", "/tower");
        fixture.Write("install/packs", "terrain", "terrain", "/terrain");
        var loaded = new SkillLoader().LoadInstallation(fixture.Root("install"));
        Assert.Empty(loaded.Errors);
        Assert.Equal(new[] { "audit", "terrain", "tower" }, loaded.Skills.Select(skill => skill.Id).Order());
    }

    [Theory]
    [InlineData(SkillScope.UserGlobal, "geometry-audit", "/audit")]
    [InlineData(SkillScope.ProjectLocal, "geometry-audit", "/audit")]
    [InlineData(SkillScope.BuiltIn, "terrain", "/terrain")]
    public void UserOverridesAndOptionalPacksCannotPinThemselves(SkillScope scope, string id, string command)
    {
        var definition = Definition(id) with { Scope = scope, SlashCommand = command, Category = "core", AlwaysOn = true };
        var disabled = new SkillCatalog([definition], [id]);
        Assert.False(disabled.IsEnabled(id));
        Assert.False(disabled.Skills[0].AlwaysOn);
        Assert.Empty(disabled.ToToolDescriptions());
        Assert.Null(disabled.ResolveSlashInvocation(command));
        var enabled = new SkillCatalog([definition]);
        Assert.True(enabled.IsEnabled(id));
        Assert.False(enabled.Skills[0].AlwaysOn);
    }

    [Theory]
    [InlineData("../../bad", "toolkit_ok")]
    [InlineData("architecture", "tool with spaces")]
    public void RejectsInvalidCategoriesAndNativeToolNames(string category, string tool)
    {
        Assert.False(new SkillValidator().Validate(Definition("panelize") with { Category = category, Tools = [tool] }).IsValid);
    }

    private static SkillDefinition Definition(string id) => new()
    {
        Id = id, Name = id, Version = "1.0.0", SlashCommand = "/" + id, Description = "Deterministic utility.",
        RhinoVersions = ["8", "9"], RootDirectory = Path.GetTempPath(), BodyMarkdown = "Inspect units and approve writes."
    };
}
