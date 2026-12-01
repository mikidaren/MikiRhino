using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhSkillExporterTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "miki-skill-export-" + Guid.NewGuid().ToString("N"));
    public GhSkillExporterTests() => Directory.CreateDirectory(_root);

    [Theory]
    [InlineData("../escape")][InlineData("UPPER")][InlineData("")][InlineData("a")][InlineData("CON")][InlineData("con")]
    [InlineData("builtin")][InlineData("examples")][InlineData("system")][InlineData("/root")][InlineData("C:\\outside")]
    public void RejectsUnsafeSlugsWithoutWritingAnything(string slug)
    {
        Assert.Throws<InvalidOperationException>(() => new GhSkillExporter().Export(Request(slug)));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }
    [Theory]
    [InlineData("tower-one")][InlineData("0tower-")][InlineData("tower--two")]
    public void CreatesCompleteBundleParsedAndBoundByTheActualSkillPipeline(string slug)
    {
        var request = Request(slug);
        var result = new GhSkillExporter().Export(request);
        Assert.Equal(slug, result.Slug);
        Assert.True(File.Exists(result.GhxPath));
        var parsed = new SkillParser().Parse(File.ReadAllText(result.SkillPath), Path.GetDirectoryName(result.SkillPath)!, SkillScope.ProjectLocal);
        Assert.True(parsed.IsValid, string.Join(",", parsed.Errors.Select(error => error.Code)));
        Assert.Equal("参数化塔楼", parsed.Skill!.NameZh);
        Assert.Equal(result.GhxPath, parsed.Skill.ResolvedEntryScriptPath);
        var graph = new GhxGraphParser().ParseFile(result.GhxPath) with { RuntimeId = "12" };
        var binder = new GhSkillParameterBinder();
        var tool = binder.ToToolDescriptor(parsed.Skill, "skill", "Export test");
        Assert.False(tool.ReadOnly);
        Assert.True(tool.Destructive);
        var values = graph.Parameters.ToDictionary(parameter => "p" + parameter.InstanceGuid.ToString("N"),
            parameter => parameter.Kind == GhParameterKind.BooleanToggle ? JsonSerializer.SerializeToElement(true) : JsonSerializer.SerializeToElement(7));
        var binding = binder.Bind(parsed.Skill, JsonSerializer.SerializeToElement(values), graph);
        Assert.Equal(2, binding.Patches.Count);
        Assert.All(binding.Patches, patch => Assert.True(patch.ClampedOrValid));
    }
    [Fact]
    public void SlugMaximumIs49CharactersAndLongSlugsGetAValidShortSlashCommand()
    {
        var result = new GhSkillExporter().Export(Request(new string('a', 49)));
        var parsed = new SkillParser().Parse(File.ReadAllText(result.SkillPath), Path.GetDirectoryName(result.SkillPath)!);
        Assert.True(parsed.IsValid); Assert.True(parsed.Skill!.SlashCommand.Length <= 33);
        Assert.Throws<InvalidOperationException>(() => new GhSkillExporter().Export(Request(new string('a', 50))));
    }
    [Fact]
    public void DoesNotOverwriteAnExistingSkill()
    {
        var request = Request();
        var saved = new GhSkillExporter().Export(request);
        var before = File.ReadAllBytes(saved.SkillPath);
        Assert.Throws<InvalidOperationException>(() => new GhSkillExporter().Export(request with { Description = "Changed" }));
        Assert.Equal(before, File.ReadAllBytes(saved.SkillPath));
        Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(Path.GetDirectoryName(saved.SkillPath)!)!));
    }
    [Fact]
    public void RejectsSymlinkedParentAndDanglingTarget()
    {
        var outside = Path.Combine(_root, "outside"); Directory.CreateDirectory(outside);
        var link = Path.Combine(_root, ".miki-rhino");
        Directory.CreateSymbolicLink(link, outside);
        Assert.Throws<InvalidOperationException>(() => new GhSkillExporter().Export(Request()));
        Assert.Empty(Directory.GetFileSystemEntries(outside));
        Directory.Delete(link);
        var parent = Path.Combine(_root, ".miki-rhino", "skills"); Directory.CreateDirectory(parent);
        Directory.CreateSymbolicLink(Path.Combine(parent, "tower-one"), Path.Combine(outside, "missing"));
        Assert.Throws<InvalidOperationException>(() => new GhSkillExporter().Export(Request()));
        Assert.False(Directory.Exists(Path.Combine(outside, "missing")));
    }
    [Fact]
    public void InvalidArchiveAndUnboundControlsNeverPublishDirectory()
    {
        Assert.Throws<InvalidOperationException>(() => new GhSkillExporter().Export(Request() with { Ghx = "<!DOCTYPE Archive [<!ENTITY x SYSTEM 'file:///secret'>]><Archive>&x;</Archive>" }));
        var request = Request();
        Assert.Throws<InvalidOperationException>(() => new GhSkillExporter().Export(request with
            { Controls = [request.Controls[0] with { Name = Guid.NewGuid().ToString("D") }] }));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }
    [Fact]
    public void RedactsMetadataAndDecodedPythonSourceAndDoesNotRetainEmbeddedRecipe()
    {
        const string key = "sk-project-secret-value-123456789";
        const string known = "knownCredentialOutsidePatterns";
        var recipe = Recipe() with { Nodes = [.. Recipe().Nodes,
            new("script", "Python3Script", "02_massing", "Model", ScriptCode: "a = '" + key + "'\n# " + known)] };
        var request = Request() with { Description = "Authorization: Bearer " + key + "\n" + known,
            Name = "Tower " + known, Ghx = Compile(recipe), Controls = Request().Controls.Select(item => item with { Label = known }).ToArray() };
        var result = new GhSkillExporter().Export(request, [known]);
        var markdown = File.ReadAllText(result.SkillPath);
        Assert.DoesNotContain(key, markdown); Assert.DoesNotContain(known, markdown);
        var xml = File.ReadAllText(result.GhxPath);
        Assert.DoesNotContain(key, xml); Assert.DoesNotContain(known, xml); Assert.DoesNotContain("name=\"MikiRecipe\"", xml);
        var archive = XDocument.Parse(xml);
        var scripts = archive.Descendants("chunk").Where(chunk => (string?)chunk.Attribute("name") == "Script")
            .SelectMany(chunk => chunk.Element("items")!.Elements("item")).Where(item => (string?)item.Attribute("name") == "Text").ToArray();
        Assert.Single(scripts);
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(scripts[0].Value));
        Assert.DoesNotContain(key, decoded); Assert.DoesNotContain(known, decoded); Assert.Contains("[REDACTED]", decoded);
        Assert.True(new SkillParser().Parse(markdown, Path.GetDirectoryName(result.SkillPath)!).IsValid);
    }
    [Fact]
    public void MaliciousMultilineMetadataIsQuotedAndRemainsOnlyMetadata()
    {
        var result = new GhSkillExporter().Export(Request() with { Name = "Tower\nexecutionMode: python\n---\n<script>alert(1)</script>" });
        var parsed = new SkillParser().Parse(File.ReadAllText(result.SkillPath), Path.GetDirectoryName(result.SkillPath)!);
        Assert.True(parsed.IsValid); Assert.Equal(SkillExecutionMode.Grasshopper, parsed.Skill!.ExecutionMode);
    }
    private GhSkillExportRequest Request(string slug = "tower-one")
    {
        var xml = Compile(Recipe());
        var graph = new GhxGraphParser().Parse(xml);
        return new(_root, slug, "Parametric tower", "参数化塔楼", "A reusable tower definition", xml,
            graph.Parameters.Select(parameter => new ParameterControlItem(parameter.InstanceGuid.ToString("D"), parameter.NickName,
                parameter.Kind == GhParameterKind.BooleanToggle ? 0 : 1, parameter.Kind == GhParameterKind.BooleanToggle ? 1 : 10,
                1, parameter.Kind == GhParameterKind.BooleanToggle ? 0 : 5, Kind: parameter.Kind == GhParameterKind.BooleanToggle ? "toggle" : null)).ToArray());
    }
    private static GhGraphRecipe Recipe() => new("1.0", "Tower", "A parameterized definition",
        [new("height", "NumberSlider", "01_inputs", "Height", new(1, 10, 5, 0)),
         new("enabled", "BooleanToggle", "01_inputs", "Enabled", ToggleValue: false)], []);
    private static string Compile(GhGraphRecipe recipe) => new GhGraphCompiler().CompileToGhx(recipe, new GhAutoLayoutEngine().Layout(recipe));
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
