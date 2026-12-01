using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Tests;

public sealed class BuiltinSkillsValidationTests
{
    [Fact]
    public void LoadsAllActualRepositorySkillFilesWithBilingualMetadataAndNoErrors()
    {
        var repository = FindRepository();
        var root = Path.Combine(repository, "skills", "builtin");
        var files = Directory.GetFiles(root, "SKILL.md", SearchOption.AllDirectories);
        var names = files.Select(path => Path.GetFileName(Path.GetDirectoryName(path))!).Order(StringComparer.Ordinal).ToArray();
        foreach (var required in new[] { "audit", "drawing", "grasshopper", "sync" }) Assert.Contains(required, names);
        var result = new SkillLoader().Load(root);
        Assert.Empty(result.Errors);
        Assert.Equal(names.Select(name => "/" + name), result.Skills.Select(skill => skill.SlashCommand));
        Assert.All(result.Skills, skill =>
        {
            Assert.Equal(SkillScope.BuiltIn, skill.Scope);
            Assert.Equal(SkillExecutionMode.Prompt, skill.ExecutionMode);
            Assert.Null(skill.EntryScript);
            Assert.Null(skill.ResolvedEntryScriptPath);
            Assert.False(string.IsNullOrWhiteSpace(skill.NameZh));
            Assert.False(string.IsNullOrWhiteSpace(skill.DescriptionZh));
            Assert.Equal(new[] { "8", "9" }, skill.RhinoVersions);
            Assert.Contains("MIT", skill.BodyMarkdown);
            Assert.Contains("__rhino_doc__", skill.BodyMarkdown);
            Assert.True(skill.BodyMarkdown.Length > 500);
        });
        Assert.True(result.Skills.Single(skill => skill.SlashCommand == "/audit").ReadOnly);
        Assert.False(result.Skills.Single(skill => skill.SlashCommand == "/sync").ReadOnly);
        Assert.False(result.Skills.Single(skill => skill.SlashCommand == "/drawing").ReadOnly);
        Assert.False(result.Skills.Single(skill => skill.SlashCommand == "/grasshopper").ReadOnly);
        Assert.Equal(files.Length, new SkillCatalog(result.Skills).ToToolDescriptions().Count);
    }

    private static string FindRepository()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "docs", "specs", "S1-03-miki-skills-engine.md")) &&
                Directory.Exists(Path.Combine(current.FullName, "skills", "builtin"))) return current.FullName;
        throw new InvalidOperationException("The actual repository skills/builtin directory was not found.");
    }
}
