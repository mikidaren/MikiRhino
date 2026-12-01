using System.Text.Json;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Tests;

public sealed class SkillLoaderTests
{
    [Theory]
    [InlineData(0, SkillScope.BuiltIn, "Built in")]
    [InlineData(1, SkillScope.UserGlobal, "User")]
    [InlineData(2, SkillScope.ProjectLocal, "Project")]
    public void HigherScopesOverrideTheSameSkillDeterministically(int highest, SkillScope expectedScope, string expectedName)
    {
        using var fixture = new SkillTestDirectory();
        fixture.Write("builtin", "sync", "cad-sync", "/sync", "Built in");
        fixture.Write("user", "sync", "cad-sync", "/sync", "User");
        fixture.Write("project", "sync", "cad-sync", "/sync", "Project");
        var result = new SkillLoader().Load(fixture.Root("builtin"), highest >= 1 ? fixture.Root("user") : null,
            highest >= 2 ? fixture.Root("project") : null);
        Assert.Empty(result.Errors);
        var skill = Assert.Single(result.Skills);
        Assert.Equal(expectedScope, skill.Scope);
        Assert.Equal(expectedName, skill.Name);
        Assert.True(Path.IsPathFullyQualified(skill.RootDirectory));
    }

    [Fact]
    public void HigherScopeOverridesEveryLowerIdOrCommandConflict()
    {
        using var fixture = new SkillTestDirectory();
        fixture.Write("builtin", "a", "first-id", "/sync");
        fixture.Write("builtin", "b", "second-id", "/drawing");
        fixture.Write("project", "override", "first-id", "/drawing");
        var result = new SkillLoader().Load(fixture.Root("builtin"), projectLocalRoot: fixture.Root("project"));
        Assert.Empty(result.Errors);
        var skill = Assert.Single(result.Skills);
        Assert.Equal("first-id", skill.Id);
        Assert.Equal("/drawing", skill.SlashCommand);
        Assert.Equal(SkillScope.ProjectLocal, skill.Scope);
    }

    [Fact]
    public void SameScopeConflictsKeepTheOrdinalFirstValidFolderAndReportDiagnostics()
    {
        using var fixture = new SkillTestDirectory();
        fixture.Write("builtin", "c-command", "other-id", "/sync");
        fixture.Write("builtin", "b-id", "cad-sync", "/different");
        fixture.Write("builtin", "a-first", "cad-sync", "/sync", "First");
        var loader = new SkillLoader();
        var first = loader.Load(fixture.Root("builtin"));
        var second = loader.Load(fixture.Root("builtin"));
        Assert.Equal("First", Assert.Single(first.Skills).Name);
        Assert.Equal(2, first.Errors.Count);
        Assert.All(first.Errors, error => Assert.Equal("skill.scopeConflict", error.Code));
        Assert.Equal(first.Errors, second.Errors);
        Assert.Equal(new[] { "id", "slashCommand" }, first.Errors.Select(error => error.Field));
    }

    [Fact]
    public void MissingDirectoriesAreEmptyAndInvalidOverridesNeverHideValidSkills()
    {
        using var fixture = new SkillTestDirectory();
        var loader = new SkillLoader();
        var empty = loader.Load(fixture.Root("missing"), fixture.Root("missing-user"), fixture.Root("missing-project"));
        Assert.Empty(empty.Skills);
        Assert.Empty(empty.Errors);
        fixture.Write("builtin", "sync", "cad-sync", "/sync");
        fixture.Write("project", "bad", "cad-sync", "/INVALID");
        var result = loader.Load(fixture.Root("builtin"), projectLocalRoot: fixture.Root("project"));
        Assert.Equal(SkillScope.BuiltIn, Assert.Single(result.Skills).Scope);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void MalformedOrOversizedFilesProduceSafeDiagnosticsWithoutCrashingTheScan()
    {
        using var fixture = new SkillTestDirectory();
        fixture.Write("builtin", "a-good", "cad-sync", "/sync");
        var bad = Path.Combine(fixture.Root("builtin"), "b-bad");
        Directory.CreateDirectory(bad);
        File.WriteAllText(Path.Combine(bad, "SKILL.md"), "---\nname: [private-key-sentinel\n---\n");
        var large = Path.Combine(fixture.Root("builtin"), "c-large");
        Directory.CreateDirectory(large);
        File.WriteAllText(Path.Combine(large, "SKILL.md"), new string('x', SkillFrontmatterParser.MaxDocumentCharacters + 1));
        var result = new SkillLoader().Load(fixture.Root("builtin"));
        Assert.Single(result.Skills);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, error => error.Code == "skill.tooLarge");
        Assert.DoesNotContain("private-key-sentinel", JsonSerializer.Serialize(result.Errors));
    }

    [Fact]
    public void MultipleBuiltinCollectionsShareConflictRulesAndStillYieldToUserAndProjectScopes()
    {
        using var fixture = new SkillTestDirectory();
        fixture.Write("builtin", "sync", "cad-sync", "/sync", "Core");
        fixture.Write("parametric", "tower", "tower-form", "/tower", "Template");
        fixture.Write("parametric", "duplicate", "cad-sync", "/sync", "Duplicate");
        var builtIns = new[] { fixture.Root("builtin"), fixture.Root("parametric") };
        var result = new SkillLoader().Load(builtIns);
        Assert.Equal("skill.scopeConflict", Assert.Single(result.Errors).Code);
        Assert.Equal(new[] { "Core", "Template" }, result.Skills.Select(skill => skill.Name));
        fixture.Write("user", "tower", "tower-form", "/tower", "User template");
        fixture.Write("project", "tower", "tower-form", "/tower", "Project template");
        var overridden = new SkillLoader().Load(builtIns, fixture.Root("user"), fixture.Root("project"));
        Assert.Equal(2, overridden.Skills.Count);
        Assert.Equal("Project template", overridden.Skills.Single(skill => skill.Id == "tower-form").Name);
        Assert.Equal(SkillScope.ProjectLocal, overridden.Skills.Single(skill => skill.Id == "tower-form").Scope);
    }
}

internal sealed class SkillTestDirectory : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "miki-skills-" + Guid.NewGuid().ToString("N"));
    public string Root(string name) => Path.Combine(_path, name);
    public string Write(string scope, string folder, string id, string command, string name = "Skill")
    {
        var directory = Path.Combine(Root(scope), folder);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "SKILL.md"), $$"""
            ---
            id: {{id}}
            name: {{name}}
            nameZh: 技能名称
            version: 1.2.3
            slashCommand: {{command}}
            description: Inspect the active document safely.
            descriptionZh: 安全检查活动文档。
            executionMode: prompt
            readOnly: true
            rhinoVersions: ["8", "9"]
            tags: ["cad", "audit"]
            entryScript: null
            parameters:
              type: object
              properties:
                mode:
                  type: string
                  enum: ["audit", "normalize"]
            ---

            Preserve exact geometry and require fresh readback.
            """);
        return directory;
    }
    public void Dispose() { if (Directory.Exists(_path)) Directory.Delete(_path, true); }
}
