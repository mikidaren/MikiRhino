using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Options.Tests;

public sealed class ParametricTemplatesValidationTests
{
    private static readonly string[] Slugs = ["adaptive-facade", "solar-courtyard", "twisted-tower", "waffle-canopy"];

    [Fact]
    public void DiscoversAllFourTemplatesTogetherWithExistingBuiltinSkills()
    {
        var root = Repository();
        var folders = Directory.GetDirectories(Path.Combine(root, "skills", "parametric"));
        Assert.Equal(Slugs, folders.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var loaded = new SkillLoader().Load([Path.Combine(root, "skills", "builtin"), Path.Combine(root, "skills", "parametric")]);
        Assert.Empty(loaded.Errors);
        var catalog = new SkillCatalog(loaded.Skills);
        Assert.All(Slugs, slug =>
        {
            var skill = Assert.IsType<SkillDefinition>(catalog.GetBySlashCommand("/" + slug));
            Assert.Equal(SkillScope.BuiltIn, skill.Scope);
            Assert.Equal(SkillExecutionMode.Grasshopper, skill.ExecutionMode);
            Assert.Contains(catalog.ToSlashCommands("zh-CN"), command => command.Id == slug && command.Name == skill.NameZh);
        });
        Assert.NotNull(catalog.GetBySlashCommand("/sync"));
        Assert.NotNull(catalog.GetBySlashCommand("/grasshopper"));
    }

    [Theory]
    [InlineData("twisted-tower")]
    [InlineData("solar-courtyard")]
    [InlineData("waffle-canopy")]
    [InlineData("adaptive-facade")]
    public void MetadataAndEverySliderBindThroughTheRealGrasshopperBinder(string slug)
    {
        var (skill, recipe, archive) = Read(slug);
        Assert.False(string.IsNullOrWhiteSpace(skill.NameZh));
        Assert.False(string.IsNullOrWhiteSpace(skill.DescriptionZh));
        Assert.Equal(slug + ".ghx", skill.EntryScript);
        Assert.Contains("__rhino_doc__", skill.BodyMarkdown);
        Assert.Contains("MIT", skill.BodyMarkdown);
        var sliders = recipe.Nodes.Where(node => node.Component == "NumberSlider").ToDictionary(node => node.NickName, StringComparer.Ordinal);
        Assert.Equal(sliders.Count, skill.ParameterMetadata.Count);
        foreach (var metadata in skill.ParameterMetadata)
        {
            var slider = sliders[metadata.Name].Slider!;
            Assert.Equal(metadata.Min, (decimal)slider.Min);
            Assert.Equal(metadata.Max, (decimal)slider.Max);
            Assert.Equal(metadata.Default, (decimal)slider.Value);
            Assert.Equal(metadata.Unit, slider.Unit);
            Assert.Equal(metadata.Step, 1m / (decimal)Math.Pow(10, slider.Decimals));
            Assert.Equal(0, (metadata.Default - metadata.Min) % metadata.Step);
            Assert.False(string.IsNullOrWhiteSpace(metadata.LabelZh));
            Assert.Contains(recipe.Wires, wire => wire.FromNodeId == sliders[metadata.Name].Id);
        }
        var graph = new GhxGraphParser().Parse(archive) with { RuntimeId = "template-test", DefinitionPath = skill.ResolvedEntryScriptPath };
        var binder = new GhSkillParameterBinder();
        var descriptor = binder.ToToolDescriptor(skill, "skill_" + slug.Replace('-', '_'), skill.Description);
        Assert.True(descriptor.Destructive);
        Assert.False(descriptor.ReadOnly);
        var defaults = JsonSerializer.SerializeToElement(skill.ParameterMetadata.ToDictionary(p => p.Name, p => p.Default));
        var binding = binder.Bind(skill, defaults, graph);
        Assert.Equal(sliders.Count, binding.Patches.Count);
        Assert.All(binding.Patches, patch => Assert.True(patch.ClampedOrValid, patch.ReasonKey));
        foreach (var metadata in skill.ParameterMetadata)
        {
            var outside = JsonSerializer.SerializeToElement(new Dictionary<string, decimal> { [metadata.Name] = metadata.Max + metadata.Step });
            Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() => binder.Bind(skill, outside, graph)).Data["i18nKey"]);
        }
    }

    [Theory]
    [InlineData("twisted-tower")]
    [InlineData("solar-courtyard")]
    [InlineData("waffle-canopy")]
    [InlineData("adaptive-facade")]
    public void EveryRecipeValidatesWithoutErrorsOrWarningsAndMatchesItsDeterministicGhx(string slug)
    {
        var (_, recipe, archive) = Read(slug);
        var catalog = GhComponentCatalog.Standard;
        Assert.All(recipe.Nodes, node => Assert.Contains(node.Component, catalog.Components.Keys));
        var validation = new GhRecipeValidator(catalog).Validate(recipe);
        Assert.True(validation.IsValid, string.Join("; ", validation.Errors.Select(error => error.Code)));
        Assert.Empty(validation.Errors);
        Assert.Empty(validation.Warnings);
        Assert.Equal(GhRecipeStage.Canonical, recipe.EffectiveStages);
        var layout = new GhAutoLayoutEngine(catalog).Layout(recipe);
        Assert.Equal(5, layout.Groups.Count);
        var boxes = layout.Nodes.Values.ToArray();
        for (var i = 0; i < boxes.Length; i++)
            foreach (var other in boxes.Skip(i + 1))
                Assert.True(boxes[i].X + boxes[i].Width <= other.X || other.X + other.Width <= boxes[i].X ||
                    boxes[i].Y + boxes[i].Height <= other.Y || other.Y + other.Height <= boxes[i].Y);
        var compiler = new GhGraphCompiler(catalog);
        Assert.Equal(archive, compiler.CompileToGhx(recipe, layout));
        Assert.Equal(archive, compiler.CompileToGhx(recipe, new GhAutoLayoutEngine(catalog).Layout(recipe)));
        Assert.Equal(JsonSerializer.Serialize(recipe, GhRecipeJson.Options), JsonSerializer.Serialize(compiler.ReadRecipe(archive), GhRecipeJson.Options));
        var graph = new GhxGraphParser().Parse(archive);
        Assert.Empty(graph.Diagnostics);
        Assert.Equal(recipe.Nodes.Count, graph.Components.Count);
        Assert.Equal(recipe.Wires.Count, graph.Wires.Count);
        Assert.All(graph.Wires, wire => Assert.NotNull(wire.SourceComponentGuid));
        if (slug is "twisted-tower" or "solar-courtyard")
            Assert.Single(graph.Components, component => component.NickName == "GFA_m2");
        if (slug == "adaptive-facade")
            Assert.Single(graph.Components, component => component.NickName == "WWR_pct");
        Assert.All(recipe.BakeTargets!, target => Assert.Equal("05_output", recipe.Nodes.Single(node => node.Id == target.NodeId).StageId));
    }

    [Theory]
    [InlineData("twisted-tower")]
    [InlineData("solar-courtyard")]
    [InlineData("waffle-canopy")]
    [InlineData("adaptive-facade")]
    public void PortableScriptsUseOnlyTheFixedCatalogPortsAndExplicitGeometryInputs(string slug)
    {
        var (_, recipe, archive) = Read(slug);
        var python = GhComponentCatalog.Standard.Components["Python3Script"];
        Assert.Equal(new[] { "x", "y" }, python.Inputs.Select(port => port.PortName));
        Assert.Equal(new[] { "out", "a" }, python.Outputs.Select(port => port.PortName));
        Assert.All(python.Inputs.Concat(python.Outputs), port => Assert.Equal(GhPortAccess.Item, port.Access));
        var scripts = recipe.Nodes.Where(node => node.Component == "Python3Script").ToArray();
        foreach (var node in scripts)
        {
            Assert.False(string.IsNullOrWhiteSpace(node.ScriptCode));
            Assert.DoesNotContain("scriptcontext", node.ScriptCode);
            Assert.DoesNotContain("ActiveDoc", node.ScriptCode);
            Assert.DoesNotContain("rhinoscriptsyntax", node.ScriptCode);
            Assert.Contains(recipe.Wires, wire => wire.ToNodeId == node.Id);
        }
        var geometryScripts = scripts.Where(node => node.StageId is "02_massing" or "03_facade").ToArray();
        Assert.NotEmpty(geometryScripts);
        Assert.All(geometryScripts, node =>
        {
            Assert.Contains("import Rhino.Geometry as rg", node.ScriptCode);
            Assert.Contains("globals().get('__rhino_doc__')", node.ScriptCode);
            Assert.Contains("model_units_per_m", node.ScriptCode);
            Assert.Contains("ModelAbsoluteTolerance / u", node.ScriptCode);
        });
        var encodedSources = XDocument.Parse(archive).Descendants("chunk").Where(chunk => (string?)chunk.Attribute("name") == "Script")
            .Select(chunk => chunk.Element("items")!.Elements("item").Single(item => (string?)item.Attribute("name") == "Text").Value);
        var sources = encodedSources.Select(value => Encoding.UTF8.GetString(Convert.FromBase64String(value))).ToArray();
        Assert.Equal(scripts.Length, sources.Length);
        Assert.All(sources, code => Assert.Contains("__rhino_doc__ = None", code));
    }

    [Fact]
    public void TowerPrototypeBindsTypedChoicesAndAnchorsAndDeclaresSemanticContracts()
    {
        var (skill, recipe, archive) = Read("twisted-tower");
        var names = skill.ParameterMetadata.Select(p => p.Name).ToArray();
        Assert.Equal(new[] { "width_m", "depth_m", "floor_count", "floor_height_m", "twist_deg", "top_scale",
            "slab_thickness_m", "model_units_per_m", "tolerance_m" }, names.Take(9));
        var graph = new GhxGraphParser().Parse(archive) with { RuntimeId = "tower-test", DefinitionPath = skill.ResolvedEntryScriptPath };
        var binder = new GhSkillParameterBinder();
        var binding = binder.Bind(skill, JsonSerializer.SerializeToElement(new { footprint_shape = "ellipse",
            twist_profile = "segmented", anchor_x_m = 20.5, anchor_y_m = -15, base_azimuth_deg = 30,
            balcony_overhang_m = 2.8, mullion_count = 42, include_balustrades = true, include_core_podium_crown = true }), graph);
        Assert.Equal(9, binding.Patches.Count);
        Assert.All(binding.Patches, patch => Assert.True(patch.ClampedOrValid, patch.ReasonKey));
        Assert.Throws<InvalidOperationException>(() => binder.Bind(skill, JsonSerializer.SerializeToElement(new { twist_profile = "arbitrary" }), graph));
        Assert.Equal(new[] { "Tower::Balcony", "Tower::Balustrade", "Tower::Core", "Tower::Crown", "Tower::Glass", "Tower::Handrail", "Tower::Mullions", "Tower::Podium" },
            recipe.BakeTargets!.Select(t => t.LayerName).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "core-clearance", "floor-count", "height", "solid-breps" },
            recipe.Contracts!.Select(c => c.Kind).Order(StringComparer.Ordinal));
    }

    private static (SkillDefinition Skill, GhGraphRecipe Recipe, string Archive) Read(string slug)
    {
        var folder = Path.Combine(Repository(), "skills", "parametric", slug);
        var parsed = new SkillParser().Parse(File.ReadAllText(Path.Combine(folder, "SKILL.md")), folder);
        Assert.True(parsed.IsValid, string.Join("; ", parsed.Errors.Select(error => error.Code)));
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "recipe.json")));
        return (parsed.Skill!, GhRecipeJson.Read<GhGraphRecipe>(json.RootElement), File.ReadAllText(Path.Combine(folder, slug + ".ghx")));
    }

    private static string Repository()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "docs", "specs", "S7-03-design-options-and-parametric-templates.md")))
                return directory.FullName;
        throw new InvalidOperationException("The actual parametric template repository was not found.");
    }
}
