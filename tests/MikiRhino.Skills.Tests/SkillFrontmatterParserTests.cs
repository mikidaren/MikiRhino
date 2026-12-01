using System.Text.Json;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Tests;

public sealed class SkillFrontmatterParserTests
{
    private const string Metadata = """
        id: cad-sync
        name: Layer and Block Sync
        nameZh: 图层与图块治理
        version: 1.0.0
        slashCommand: /sync
        description: Inspect naming and geometry.
        descriptionZh: 检查命名与几何。
        executionMode: prompt
        readOnly: false
        rhinoVersions: ["8", "9"]
        tags: [cad, audit]
        entryScript: null
        parameters:
          type: object
          properties:
            mode:
              type: string
              enum: [audit, normalize]
            scale:
              type: number
              minimum: 0.125
              default: 1e-3
            options:
              type: object
              additionalProperties: false
              properties:
                code:
                  type: string
                  default: "8"
                optional:
                  default: null
          required: [mode]
        """;

    [Theory]
    [InlineData("\n", false)]
    [InlineData("\r\n", false)]
    [InlineData("\n", true)]
    [InlineData("\r\n", true)]
    public void ParsesMetadataAndNestedSchemaWhilePreservingMarkdownExactly(string newline, bool bom)
    {
        var body = newline + "# Guidance" + newline + "Keep **exact geometry**." + newline + "---" + newline;
        var metadata = Metadata.Replace("\r\n", "\n").Replace("\n", newline);
        var text = (bom ? "\uFEFF" : "") + "---" + newline + metadata + newline + "---" + newline + body;
        var result = new SkillFrontmatterParser().Parse(text, "skill-root", SkillScope.ProjectLocal);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        var skill = Assert.IsType<SkillDefinition>(result.Skill);
        Assert.Equal("cad-sync", skill.Id);
        Assert.Equal("图层与图块治理", skill.NameZh);
        Assert.Equal("检查命名与几何。", skill.DescriptionZh);
        Assert.Equal("1.0.0", skill.Version);
        Assert.Equal("/sync", skill.SlashCommand);
        Assert.Equal(SkillExecutionMode.Prompt, skill.ExecutionMode);
        Assert.False(skill.ReadOnly);
        Assert.Equal(new[] { "8", "9" }, skill.RhinoVersions);
        Assert.Equal(new[] { "cad", "audit" }, skill.Tags);
        Assert.Null(skill.EntryScript);
        Assert.Null(skill.ResolvedEntryScriptPath);
        Assert.Equal("skill-root", skill.RootDirectory);
        Assert.Equal(SkillScope.ProjectLocal, skill.Scope);
        Assert.Equal(body, skill.BodyMarkdown);
        var properties = skill.Parameters.GetProperty("properties");
        Assert.Equal("audit", properties.GetProperty("mode").GetProperty("enum")[0].GetString());
        Assert.Equal(0.125m, properties.GetProperty("scale").GetProperty("minimum").GetDecimal());
        Assert.Equal(0.001m, properties.GetProperty("scale").GetProperty("default").GetDecimal());
        Assert.False(properties.GetProperty("options").GetProperty("additionalProperties").GetBoolean());
        var nested = properties.GetProperty("options").GetProperty("properties");
        Assert.Equal(JsonValueKind.String, nested.GetProperty("code").GetProperty("default").ValueKind);
        Assert.Equal("8", nested.GetProperty("code").GetProperty("default").GetString());
        Assert.Equal(JsonValueKind.Null, nested.GetProperty("optional").GetProperty("default").ValueKind);
    }

    [Theory]
    [InlineData("", "skill.frontmatterMissing")]
    [InlineData("# No frontmatter", "skill.frontmatterMissing")]
    [InlineData("  ---\nid: cad-sync\n---", "skill.frontmatterMissing")]
    [InlineData("---\nid: cad-sync", "skill.frontmatterUnclosed")]
    public void RejectsMissingDelimiters(string document, string code)
    {
        var result = new SkillFrontmatterParser().Parse(document, "root");
        Assert.False(result.IsValid);
        Assert.Null(result.Skill);
        Assert.Equal(code, Assert.Single(result.Errors).Code);
    }

    [Fact]
    public void SupportsBlockScalarsAndLeavesMissingSemanticFieldsForTheValidator()
    {
        var result = new SkillFrontmatterParser().Parse("---\nname: Demo\ndescription: |\n  First line.\n  Second line.\n---\nbody", "root");
        Assert.True(result.IsValid);
        Assert.Equal("First line.\nSecond line.\n", result.Skill!.Description);
        Assert.Equal("", result.Skill.Id);
        Assert.Empty(result.Skill.RhinoVersions);
        Assert.Equal("object", result.Skill.Parameters.GetProperty("type").GetString());
        Assert.Equal("body", result.Skill.BodyMarkdown);
    }

    [Theory]
    [InlineData("python", SkillExecutionMode.Python)]
    [InlineData("grasshopper", SkillExecutionMode.Grasshopper)]
    public void ParsesExecutionModeAndRelativeEntryWithoutExecutingOrResolvingFiles(string mode, SkillExecutionMode expected)
    {
        var result = new SkillFrontmatterParser().Parse($"---\nexecutionMode: {mode}\nentryScript: scripts/tool.py\nreadOnly: true\n---\nInstructions", "missing-root");
        Assert.True(result.IsValid);
        Assert.Equal(expected, result.Skill!.ExecutionMode);
        Assert.Equal("scripts/tool.py", result.Skill.EntryScript);
        Assert.True(result.Skill.ReadOnly);
        Assert.Null(result.Skill.ResolvedEntryScriptPath);
    }

    [Theory]
    [InlineData("readOnly: \"false\"")]
    [InlineData("name: 42")]
    [InlineData("executionMode: 1")]
    [InlineData("executionMode: bash")]
    [InlineData("rhinoVersions: [8, 9]")]
    [InlineData("tags: text")]
    [InlineData("parameters: []")]
    [InlineData("entryScript: 7")]
    [InlineData("unexpected: private-api-key-sentinel")]
    public void RejectsInvalidMetadataTypesWithoutEchoingInput(string metadata)
    {
        var result = new SkillFrontmatterParser().Parse("---\n" + metadata + "\n---\n", "root");
        Assert.False(result.IsValid);
        Assert.Equal("skill.invalidMetadata", Assert.Single(result.Errors).Code);
        Assert.DoesNotContain("private-api-key-sentinel", JsonSerializer.Serialize(result.Errors));
    }

    [Theory]
    [InlineData("id: cad-sync\nid: other")]
    [InlineData("parameters: {type: object, properties: {mode: {type: string, type: number}}}")]
    public void RejectsDuplicateMappingKeysAtEveryDepth(string metadata)
    {
        var result = new SkillFrontmatterParser().Parse("---\n" + metadata + "\n---", "root");
        Assert.Equal("skill.duplicateField", Assert.Single(result.Errors).Code);
        Assert.Null(result.Skill);
    }

    [Theory]
    [InlineData("name: &value Demo")]
    [InlineData("name: *unknown")]
    [InlineData("name: !custom Demo")]
    [InlineData("name: !!str Demo")]
    [InlineData("? [complex, key]\n: value")]
    public void RejectsAliasAnchorTagAndComplexKeyFeatures(string metadata)
    {
        var result = new SkillFrontmatterParser().Parse("---\n" + metadata + "\n---", "root");
        Assert.Equal("skill.unsupportedYaml", Assert.Single(result.Errors).Code);
        Assert.Null(result.Skill);
    }

    [Fact]
    public void SanitizesMalformedYamlDiagnostics()
    {
        var result = new SkillFrontmatterParser().Parse("---\nname: [private-api-key-sentinel\n---", "root");
        Assert.Equal("skill.invalidYaml", Assert.Single(result.Errors).Code);
        Assert.DoesNotContain("private-api-key-sentinel", JsonSerializer.Serialize(result.Errors));
    }

    [Fact]
    public void BoundsDocumentFrontmatterDepthAndNodeCountsBeforeExpansion()
    {
        var parser = new SkillFrontmatterParser();
        Assert.Equal("skill.tooLarge", Assert.Single(parser.Parse(new string('x', SkillFrontmatterParser.MaxDocumentCharacters + 1), "root").Errors).Code);
        Assert.Equal("skill.tooLarge", Assert.Single(parser.Parse("---\nname: " + new string('x', SkillFrontmatterParser.MaxFrontmatterCharacters) + "\n---", "root").Errors).Code);
        Assert.Equal("skill.tooDeep", Assert.Single(parser.Parse("---\nparameters: " + new string('[', 40) + "0" + new string(']', 40) + "\n---", "root").Errors).Code);
        Assert.Equal("skill.tooDeep", Assert.Single(parser.Parse("---\nparameters: {enum: [" + string.Join(',', Enumerable.Repeat("0", 9000)) + "]}\n---", "root").Errors).Code);
    }
}
