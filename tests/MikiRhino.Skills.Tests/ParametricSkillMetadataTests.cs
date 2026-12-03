using System.Text.Json;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Tests;

public sealed class ParametricSkillMetadataTests
{
    private const string Parameter = """
        - name: tower_height
          label: Height
          label_zh: 高度
          min: 10
          max: 100
          step: 0.5
          default: 25
          unit: m
        """;
    private static SkillParseResult Parse(string metadata) => new SkillFrontmatterParser().Parse("---\n" + metadata + "\n---\nGuidance", "missing-root");

    [Fact]
    public void AliasesPreserveCanonicalModelFieldsAndNumericMetadataWithoutChangingTheBinderSchema()
    {
        var result = Parse("name_zh: 扭转塔楼\ndescription_zh: 楼板与建筑面积\nexecutionMode: grasshopper\nghx: tower.ghx\nparameters:\n" + Parameter);
        Assert.True(result.IsValid);
        var skill = result.Skill!;
        Assert.Equal("扭转塔楼", skill.NameZh);
        Assert.Equal("楼板与建筑面积", skill.DescriptionZh);
        Assert.Equal("tower.ghx", skill.EntryScript);
        Assert.Equal(new SkillParameterMetadata("tower_height", "Height", "高度", 10, 100, 0.5m, 25, "m"), Assert.Single(skill.ParameterMetadata));
        Assert.IsAssignableFrom<System.Collections.IList>(skill.ParameterMetadata);
        Assert.Throws<NotSupportedException>(() => ((IList<SkillParameterMetadata>)skill.ParameterMetadata).Clear());
        var rule = skill.Parameters.GetProperty("properties").GetProperty("tower_height");
        Assert.Equal(new[] { "type", "title", "minimum", "maximum" }, rule.EnumerateObject().Select(p => p.Name));
        Assert.Equal("number", rule.GetProperty("type").GetString());
        Assert.Equal("Height", rule.GetProperty("title").GetString());
        Assert.False(skill.Parameters.GetProperty("additionalProperties").GetBoolean());
        Assert.Equal("Guidance", skill.BodyMarkdown);
    }

    [Theory]
    [InlineData("name_zh: 一\nnameZh: 一", "skill.duplicateField")]
    [InlineData("description_zh: 一\ndescriptionZh: 二", "skill.duplicateField")]
    [InlineData("executionMode: grasshopper\nghx: one.ghx\nentryScript: one.ghx", "skill.duplicateField")]
    [InlineData("executionMode: python\nghx: one.ghx", "skill.invalidMetadata")]
    [InlineData("ghx: one.ghx", "skill.invalidMetadata")]
    [InlineData("name_zh: 5", "skill.invalidMetadata")]
    public void AmbiguousAliasesAndInvalidModesAreRejected(string metadata, string code)
    {
        var result = Parse(metadata);
        Assert.False(result.IsValid);
        Assert.Equal(code, Assert.Single(result.Errors).Code);
    }

    [Theory]
    [InlineData("step: 0.5", "step: 0")]
    [InlineData("default: 25", "default: 25.1")]
    [InlineData("default: 25", "default: 101")]
    [InlineData("max: 100", "max: 10")]
    [InlineData("unit: m", "unit: null")]
    [InlineData("label_zh: 高度", "label_zh: ''")]
    [InlineData("min: 10", "min: '10'")]
    [InlineData("min: 10", "min: 1e100")]
    [InlineData("name: tower_height", "name: '../height'")]
    [InlineData("unit: m", "unit: m\n  unexpected: secret-sentinel")]
    public void RejectsInvalidListParametersWithBoundedSafeDiagnostics(string before, string after)
    {
        var result = Parse("parameters:\n" + Parameter.Replace(before, after, StringComparison.Ordinal));
        Assert.False(result.IsValid);
        Assert.DoesNotContain("secret-sentinel", JsonSerializer.Serialize(result.Errors));
    }

    [Fact]
    public void NumericMetadataCanCoexistWithBoundedTypedGrasshopperOptions()
    {
        var result = Parse("executionMode: grasshopper\nghx: tower.ghx\nparameters:\n" + Parameter +
            "\nparameterOptions:\n  shape: {type: string, enum: [rectangle, ellipse]}\n  details: {type: boolean}\n");
        Assert.True(result.IsValid);
        Assert.Single(result.Skill!.ParameterMetadata);
        var properties = result.Skill.Parameters.GetProperty("properties");
        Assert.Equal("string", properties.GetProperty("shape").GetProperty("type").GetString());
        Assert.Equal("boolean", properties.GetProperty("details").GetProperty("type").GetString());
        Assert.False(Parse("parameters:\n" + Parameter + "\nparameterOptions:\n  details: {type: boolean}\n").IsValid);
    }

    [Fact]
    public void DuplicateListNamesAreRejectedAndGuidNamesRemainUsableForExportedBindings()
    {
        Assert.Equal("skill.duplicateField", Assert.Single(Parse("parameters:\n" + Parameter + "\n" + Parameter).Errors).Code);
        const string id = "5c9e4ef2-0d04-46d9-b035-5ace167c884f";
        var result = Parse("parameters:\n" + Parameter.Replace("tower_height", id).Replace("step: 0.5", "step: 1"));
        Assert.True(result.IsValid);
        Assert.Equal("integer", result.Skill!.Parameters.GetProperty("properties").GetProperty(id).GetProperty("type").GetString());
    }

    [Fact]
    public void FacadeValidatesCatalogMetadataAndEntryPathsAfterParsing()
    {
        var result = new SkillParser().Parse("---\nname: Incomplete\n---\nGuidance", "root");
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "skill.invalidId");
        using var fixture = new SkillTestDirectory();
        var folder = fixture.Write("builtin", "tower", "tower-form", "/tower");
        var valid = new SkillParser().Parse(File.ReadAllText(Path.Combine(folder, "SKILL.md")), folder);
        Assert.True(valid.IsValid);
        Assert.True(Path.IsPathFullyQualified(valid.Skill!.RootDirectory));
    }
}
