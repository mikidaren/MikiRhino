using System.Text.Json;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhSkillParameterBinderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "miki-gh-skill-" + Guid.NewGuid().ToString("N"));
    private readonly string _entry;
    private readonly SkillDefinition _skill;
    private readonly GhGraphSnapshot _graph;
    private const string Schema = """
        {"type":"object","properties":{
          "width":{"type":"number","minimum":2,"maximum":25,"x-gh-target":"11111111-1111-4111-8111-111111111111"},
          "Label":{"type":"string","minLength":1,"maxLength":40},
          "Enabled":{"type":"boolean"}
        },"required":["width"],"additionalProperties":false}
        """;

    public GhSkillParameterBinderTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "definitions", "nested"));
        _entry = Path.Combine(_root, "definitions", "nested", "pavilion.ghx");
        File.WriteAllText(_entry, GhTestData.Xml());
        _skill = new SkillValidator().Validate(new SkillDefinition
        {
            Id = "pavilion", Name = "Pavilion", Description = "Set pavilion parameters.", Version = "1.0.0", SlashCommand = "/pavilion",
            ExecutionMode = SkillExecutionMode.Grasshopper, RhinoVersions = ["8", "9"], RootDirectory = _root,
            EntryScript = "definitions/nested/pavilion.ghx", Parameters = Json(Schema)
        }).Skill!;
        _graph = GhTestData.Graph() with { RuntimeId = "18446744073709551000", DefinitionPath = _entry, RuntimeDiagnosticsAvailable = true };
    }

    [Fact]
    public void MapsExplicitGuidsAndDefaultNicknamesIntoValidatedPatches()
    {
        var binding = Bind("""{"width":14.25,"Label":"Courtyard","Enabled":false}""");
        Assert.Equal(_entry, binding.DefinitionPath);
        Assert.False(binding.ReadOnly);
        Assert.Equal(3, binding.Patches.Count);
        Assert.All(binding.Patches, item => Assert.True(item.ClampedOrValid));
        Assert.Equal(GhTestData.SpanId, binding.Patches[0].InstanceGuid);
        Assert.Equal(14.25m, binding.Patches[0].Value!.Value.GetDecimal());
        Assert.Equal("Courtyard", binding.Patches[1].Value!.Value.GetString());
        Assert.False(binding.Patches[2].Value!.Value.GetBoolean());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"width\":10,\"unmapped\":3}")]
    [InlineData("{\"width\":10,\"width\":12}")]
    [InlineData("{\"width\":\"12\"}")]
    [InlineData("{\"width\":1}")]
    [InlineData("{\"width\":26}")]
    [InlineData("{\"width\":1e100}")]
    [InlineData("{\"width\":12,\"Label\":\"\"}")]
    [InlineData("{\"width\":12,\"Enabled\":\"true\"}")]
    public void RejectsMissingUnknownDuplicateMistypedAndOutOfSchemaArguments(string json) =>
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() => Bind(json)).Data["i18nKey"]);

    [Fact]
    public void PropagatesControlValidationWithoutApplyingOrClamping()
    {
        var binding = Bind("{\"width\":12.345}");
        Assert.False(binding.Patches[0].ClampedOrValid);
        Assert.Equal("gh.patch.precision", binding.Patches[0].ReasonKey);
        Assert.Equal(12.5m, _graph.Parameters.Single(item => item.InstanceGuid == GhTestData.SpanId).CurrentValue.GetDecimal());
    }

    [Fact]
    public void KeepsReadonlyBindingsAsProposalsAndGatesWritableSkillRecomputation()
    {
        var binder = new GhSkillParameterBinder();
        var readOnly = _skill with { ReadOnly = true };
        Assert.True(binder.Bind(readOnly, Json("{\"width\":13}"), _graph).ReadOnly);
        var writeTool = binder.ToToolDescriptor(_skill, "skill_pavilion", "Pavilion");
        Assert.True(writeTool.Destructive);
        Assert.False(writeTool.ReadOnly);
        var readTool = binder.ToToolDescriptor(readOnly, "skill_pavilion", "Pavilion");
        Assert.True(readTool.ReadOnly);
        Assert.False(readTool.Destructive);
        Assert.False(writeTool.Parameters.GetProperty("properties").GetProperty("width").TryGetProperty("x-gh-target", out _));
        Assert.True(_skill.Parameters.GetProperty("properties").GetProperty("width").TryGetProperty("x-gh-target", out _));
    }

    [Fact]
    public void RequiresTheEntryToMatchTheAlreadyOpenDefinition()
    {
        var binder = new GhSkillParameterBinder();
        Assert.Equal("gh.skill.definition", Assert.Throws<InvalidOperationException>(() =>
            binder.Bind(_skill, Json("{\"width\":12}"), _graph with { DefinitionPath = Path.Combine(_root, "other.ghx") })).Data["i18nKey"]);
        Assert.Equal("gh.skill.definition", Assert.Throws<InvalidOperationException>(() =>
            binder.Bind(_skill, Json("{\"width\":12}"), _graph with { RuntimeId = null })).Data["i18nKey"]);
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() =>
            binder.Bind(_skill with { ExecutionMode = SkillExecutionMode.Python }, Json("{\"width\":12}"), _graph)).Data["i18nKey"]);
    }

    [Theory]
    [InlineData("definitions\\nested/pavilion.ghx")]
    [InlineData("definitions/nested\\pavilion.ghx")]
    public void NormalizesMixedEntrySeparatorsOnWindowsAndLinux(string entry)
    {
        var skill = new SkillValidator().Validate(_skill with { EntryScript = entry }).Skill!;
        Assert.NotNull(skill);
        Assert.Equal(_entry, new GhSkillParameterBinder().Bind(skill, Json("{\"width\":12}"), _graph).DefinitionPath);
    }

    [Fact]
    public void RevalidatesDeletedEscapingOrReboundEntryFiles()
    {
        var binder = new GhSkillParameterBinder();
        Assert.Equal("gh.skill.path", Assert.Throws<InvalidOperationException>(() => binder.ValidateEntry(_skill with { EntryScript = "../escape.ghx" })).Data["i18nKey"]);
        Assert.Equal("gh.skill.path", Assert.Throws<InvalidOperationException>(() => binder.ValidateEntry(_skill with { ResolvedEntryScriptPath = Path.Combine(_root, "other.ghx") })).Data["i18nKey"]);
        File.Delete(_entry);
        Assert.Equal("gh.skill.path", Assert.Throws<InvalidOperationException>(() => binder.ValidateEntry(_skill)).Data["i18nKey"]);
    }

    [Theory]
    [InlineData("{\"type\":\"number\",\"minimum\":\"2\"}")]
    [InlineData("{\"type\":\"array\"}")]
    [InlineData("{\"type\":\"number\",\"x-gh-target\":4}")]
    [InlineData("{\"type\":\"number\",\"type\":\"number\"}")]
    [InlineData("{\"type\":\"number\",\"multipleOf\":2}")]
    [InlineData("{\"type\":\"number\",\"exclusiveMinimum\":2}")]
    [InlineData("{\"type\":\"number\",\"exclusiveMaximum\":20}")]
    public void RejectsMalformedOrUnsupportedPropertyContracts(string rule)
    {
        var skill = _skill with { Parameters = Json("{\"type\":\"object\",\"properties\":{\"width\":" + rule + "},\"required\":[\"width\"]}") };
        var binder = new GhSkillParameterBinder();
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() => binder
            .Bind(skill, Json("{\"width\":12}"), _graph)).Data["i18nKey"]);
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() => binder
            .ToToolDescriptor(skill, "skill_pavilion", "Pavilion")).Data["i18nKey"]);
    }

    [Theory]
    [InlineData("\"allOf\":[{\"properties\":{\"width\":{\"maximum\":10}}}]")]
    [InlineData("\"oneOf\":[{\"required\":[\"Label\"]}]")]
    [InlineData("\"not\":{\"required\":[\"width\"]}")]
    [InlineData("\"if\":{\"required\":[\"width\"]},\"then\":{\"required\":[\"Label\"]}")]
    [InlineData("\"minProperties\":3")]
    [InlineData("\"maxProperties\":0")]
    [InlineData("\"type\":\"object\"")]
    [InlineData("\"properties\":{}")]
    [InlineData("\"required\":[\"Label\"]")]
    [InlineData("\"additionalProperties\":true")]
    [InlineData("\"title\":\"first\",\"title\":\"second\"")]
    public void RejectsUnsupportedTopLevelConstraintsAndDuplicateSchemaKeysBeforeProjectionOrBinding(string extra)
    {
        var skill = _skill with { Parameters = Json(Schema.TrimEnd()[..^1] + "," + extra + "}") };
        var binder = new GhSkillParameterBinder();
        // 20 satisfies the normal property/slider bounds; top-level allOf must never be silently ignored.
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() =>
            binder.Bind(skill, Json("{\"width\":20}"), _graph)).Data["i18nKey"]);
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() =>
            binder.ToToolDescriptor(skill, "skill_pavilion", "Pavilion")).Data["i18nKey"]);
    }

    [Theory]
    [InlineData("{\"type\":\"object\",\"properties\":{\"width\":{\"type\":\"number\"},\"width\":{\"type\":\"number\"}}}")]
    [InlineData("{\"type\":\"object\",\"properties\":{\"width\":{\"type\":\"number\"}},\"required\":[\"width\",\"width\"]}")]
    [InlineData("{\"type\":\"object\",\"properties\":{},\"required\":[\"unknown\"]}")]
    [InlineData("{\"type\":\"object\",\"properties\":{},\"additionalProperties\":true}")]
    [InlineData("{\"type\":\"object\",\"properties\":{},\"description\":false}")]
    public void SharedSchemaValidatorRejectsAmbiguousOrUnsupportedMetadata(string schema)
    {
        var skill = _skill with { Parameters = Json(schema) };
        var binder = new GhSkillParameterBinder();
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() =>
            binder.Bind(skill, Json("{}"), _graph)).Data["i18nKey"]);
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() =>
            binder.ToToolDescriptor(skill, "skill_pavilion", "Pavilion")).Data["i18nKey"]);
    }

    [Fact]
    public void AllowsDocumentedAnnotationsAndProjectsTheStrictUnknownArgumentBoundary()
    {
        var skill = _skill with { Parameters = Json("""
            {"type":"object","title":"Pavilion","description":"Parameter controls","$comment":"No solver execution during projection",
             "properties":{"width":{"type":"number","x-gh-target":"Span","title":"Width","description":"Pavilion span","$comment":"Measured in metres"}}}
            """) };
        var binder = new GhSkillParameterBinder();
        Assert.True(binder.Bind(skill, Json("{\"width\":20}"), _graph).Patches.Single().ClampedOrValid);
        var descriptor = binder.ToToolDescriptor(skill, "skill_pavilion", "Pavilion");
        Assert.False(descriptor.Parameters.GetProperty("additionalProperties").GetBoolean());
        Assert.False(descriptor.Parameters.GetProperty("properties").GetProperty("width").TryGetProperty("x-gh-target", out _));
    }

    [Fact]
    public void ChecksEnumsAndDetectsTwoArgumentsMappedToOneControl()
    {
        var skill = _skill with { Parameters = Json("""
            {"type":"object","properties":{"first":{"type":"number","enum":[12,14],"x-gh-target":"Span"},"second":{"type":"number","x-gh-target":"Span"}}}
            """) };
        var binder = new GhSkillParameterBinder();
        Assert.Throws<InvalidOperationException>(() => binder.Bind(skill, Json("{\"first\":13}"), _graph));
        var binding = binder.Bind(skill, Json("{\"first\":12,\"second\":14}"), _graph);
        Assert.Equal("gh.patch.duplicate", binding.Patches[1].ReasonKey);
    }

    [Fact]
    public void StringLengthsCountUnicodeScalarsConsistentlyWithTheProjectedSchema()
    {
        var binder = new GhSkillParameterBinder();
        var exactlyOne = _skill with { Parameters = Json("""
            {"type":"object","properties":{"Label":{"type":"string","minLength":1,"maxLength":1}},"required":["Label"]}
            """) };
        Assert.True(binder.Bind(exactlyOne, Json("{\"Label\":\"🌳\"}"), _graph).Patches.Single().ClampedOrValid);
        var minimumTwo = exactlyOne with { Parameters = Json("""
            {"type":"object","properties":{"Label":{"type":"string","minLength":2}},"required":["Label"]}
            """) };
        Assert.Equal("gh.skill.invalid", Assert.Throws<InvalidOperationException>(() =>
            binder.Bind(minimumTwo, Json("{\"Label\":\"🌳\"}"), _graph)).Data["i18nKey"]);
    }

    private GhSkillBinding Bind(string json) => new GhSkillParameterBinder().Bind(_skill, Json(json), _graph);
    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);
    public void Dispose() => Directory.Delete(_root, recursive: true);
}
