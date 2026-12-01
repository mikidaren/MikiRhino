using System.Diagnostics;
using System.Text.Json;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Tests;

public sealed class SkillValidatorTests
{
    private readonly SkillValidator _validator = new();

    [Fact]
    public void ResolvesPortableRelativePathAndCopiesMetadataWithoutMutatingTheInput()
    {
        using var fixture = new SkillDirectory();
        var versions = new List<string> { "8", "9" };
        var tags = new List<string> { "cad" };
        using var document = JsonDocument.Parse("""{"type":"object","properties":{"mode":{"type":"string"}}}""");
        var source = Valid(fixture.Root) with
        {
            EntryScript = @"scripts\inspect.py", RhinoVersions = versions, Tags = tags,
            Parameters = document.RootElement, ResolvedEntryScriptPath = "/untrusted/previous/path.py",
        };
        var result = _validator.Validate(source);
        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal(Path.Combine(fixture.Root, "scripts", "inspect.py"), result.Skill!.ResolvedEntryScriptPath);
        Assert.Equal(@"scripts\inspect.py", source.EntryScript);
        Assert.Equal("/untrusted/previous/path.py", source.ResolvedEntryScriptPath);
        versions.Clear(); tags.Clear(); document.Dispose();
        Assert.Equal(new[] { "8", "9" }, result.Skill.RhinoVersions);
        Assert.Equal(new[] { "cad" }, result.Skill.Tags);
        Assert.Equal("object", result.Skill.Parameters.GetProperty("type").GetString());
    }

    [Theory]
    [InlineData(SkillExecutionMode.Prompt)]
    [InlineData(SkillExecutionMode.Python)]
    [InlineData(SkillExecutionMode.Grasshopper)]
    public void EntryScriptIsOptionalAndPreexistingResolvedPathsAreNotTrusted(SkillExecutionMode mode)
    {
        using var fixture = new SkillDirectory();
        var result = _validator.Validate(Valid(fixture.Root) with { ExecutionMode = mode, ResolvedEntryScriptPath = "/elsewhere.py" });
        Assert.True(result.IsValid);
        Assert.Null(result.Skill!.ResolvedEntryScriptPath);
    }

    [Theory]
    [InlineData("", "skill.invalidId")]
    [InlineData("Invalid_ID", "skill.invalidId")]
    [InlineData("9-cad", "skill.invalidId")]
    [InlineData("cad\n", "skill.invalidId")]
    public void RejectsInvalidIds(string id, string code)
    {
        using var fixture = new SkillDirectory();
        AssertError(_validator.Validate(Valid(fixture.Root) with { Id = id }), code, "id");
    }

    [Theory]
    [InlineData("/a")]
    [InlineData("/SYNC")]
    [InlineData("sync")]
    [InlineData("/bad_command")]
    [InlineData("/sync\n")]
    [InlineData("/sync extra")]
    [InlineData("/abcdefghijklmnopqrstuvwxyzabcdefg")]
    public void EnforcesTheExactSlashCommandSyntax(string command)
    {
        using var fixture = new SkillDirectory();
        AssertError(_validator.Validate(Valid(fixture.Root) with { SlashCommand = command }), "skill.invalidSlash", "slashCommand");
    }

    [Theory]
    [InlineData("1.0.0", true)]
    [InlineData("0.0.0-alpha.0+build.01", true)]
    [InlineData("2.13.4-rc.12", true)]
    [InlineData("01.0.0", false)]
    [InlineData("1.0", false)]
    [InlineData("1.0.0-alpha.01", false)]
    [InlineData("1.0.0-", false)]
    [InlineData("v1.0.0", false)]
    [InlineData("1.0.0\n", false)]
    public void ValidatesFullSemanticVersions(string version, bool valid)
    {
        using var fixture = new SkillDirectory();
        var result = _validator.Validate(Valid(fixture.Root) with { Version = version });
        if (valid) Assert.True(result.IsValid);
        else AssertError(result, "skill.invalidVersion", "version");
    }

    [Fact]
    public void RejectsMissingDescriptionsInvalidEnumsAndMalformedMetadata()
    {
        using var fixture = new SkillDirectory();
        var result = _validator.Validate(Valid(fixture.Root) with
        {
            Name = " ", Description = "\t", ExecutionMode = (SkillExecutionMode)99, Scope = (SkillScope)99,
            RhinoVersions = ["7"], Tags = ["cad", "cad"], Parameters = JsonSerializer.SerializeToElement("not a schema"),
        });
        Assert.False(result.IsValid);
        Assert.Null(result.Skill);
        Assert.Equal(new[] { "skill.invalidDescription", "skill.invalidMode", "skill.invalidName", "skill.invalidParameters",
            "skill.invalidRhinoVersions", "skill.invalidScope", "skill.invalidTags" }, result.Errors.Select(error => error.Code).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("../../secret.py")]
    [InlineData(@"..\..\secret.py")]
    [InlineData("scripts/../secret.py")]
    [InlineData("/etc/secret.py")]
    [InlineData(@"C:\evil.py")]
    [InlineData("C:/evil.py")]
    [InlineData("C:evil.py")]
    [InlineData(@"\\server\share\evil.py")]
    [InlineData("//server/share/evil.py")]
    [InlineData(@"\\?\C:\evil.py")]
    [InlineData("scripts/file.py:secret")]
    [InlineData("scripts/.. /secret.py")]
    [InlineData("scripts./secret.py")]
    [InlineData("scripts/file.py ")]
    [InlineData("scripts/file.py.")]
    [InlineData("scripts/evil\0.py")]
    [InlineData("scripts/evil\n.py")]
    [InlineData("scripts/CON.py")]
    [InlineData("scripts/NUL")]
    [InlineData("scripts/LPT1.py")]
    [InlineData("scripts/")]
    [InlineData(".")]
    [InlineData(" ")]
    public void RejectsTraversalAndWindowsPathFormsOnEveryPlatform(string path)
    {
        using var fixture = new SkillDirectory();
        AssertError(_validator.Validate(Valid(fixture.Root) with { EntryScript = path }), "skill.unsafePath", "entryScript");
    }

    [Fact]
    public void RequiresAValidRootAndNeverResolvesThroughRegularFileParents()
    {
        using var fixture = new SkillDirectory();
        AssertError(_validator.Validate(Valid("") with { EntryScript = "script.py" }), "skill.invalidRoot", "rootDirectory");
        var parent = Path.Combine(fixture.Root, "scripts");
        File.WriteAllText(parent, "not a directory");
        AssertError(_validator.Validate(Valid(fixture.Root) with { EntryScript = "scripts/inspect.py" }), "skill.unsafePath", "entryScript");
        AssertError(_validator.Validate(Valid(parent)), "skill.invalidRoot", "rootDirectory");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsLinkedAndDanglingDirectoryComponents(bool dangling)
    {
        using var fixture = new SkillDirectory();
        var outside = Path.Combine(fixture.Container, "outside");
        Directory.CreateDirectory(outside);
        var link = Path.Combine(fixture.Root, "scripts");
        fixture.LinkDirectory(link, outside);
        if (dangling) Directory.Delete(outside);
        AssertError(_validator.Validate(Valid(fixture.Root) with { EntryScript = "scripts/inspect.py" }), "skill.unsafePath", "entryScript");
    }

    [Fact]
    public void RejectsLinkedSkillRootsAndDoesNotEchoInvalidMetadata()
    {
        using var fixture = new SkillDirectory();
        var link = Path.Combine(fixture.Container, "linked-skill");
        fixture.LinkDirectory(link, fixture.Root);
        AssertError(_validator.Validate(Valid(link)), "skill.invalidRoot", "rootDirectory");
        const string sentinel = "private-api-key-sentinel";
        var errors = _validator.Validate(Valid(fixture.Root) with { Id = sentinel + "!", EntryScript = "../" + sentinel }).Errors;
        Assert.DoesNotContain(sentinel, JsonSerializer.Serialize(errors));
        Assert.All(errors, error => { Assert.False(string.IsNullOrWhiteSpace(error.Message)); Assert.False(string.IsNullOrWhiteSpace(error.GetMessage("zh-CN"))); });
    }

    private static void AssertError(SkillValidationResult result, string code, string field)
    {
        Assert.False(result.IsValid);
        Assert.Null(result.Skill);
        Assert.Contains(result.Errors, error => error.Code == code && error.Field == field);
    }

    private static SkillDefinition Valid(string root) => new()
    {
        Id = "cad-sync", Name = "Layer and block sync", Version = "1.0.0", SlashCommand = "/sync",
        Description = "Inspect layers and block instances.", RhinoVersions = ["8", "9"], Tags = ["cad"],
        RootDirectory = root, BodyMarkdown = "Inspect before editing.",
    };

    private static void LinkDirectory(string path, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(path, target); return; }
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/d", "/c", "mklink", "/J", path, target }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not create the test junction.");
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, "Could not create the test junction: " + process.StandardError.ReadToEnd());
    }

    private sealed class SkillDirectory : IDisposable
    {
        private readonly List<string> _links = [];
        public string Container { get; } = Path.Combine(Path.GetTempPath(), "miki-skill-validation-" + Guid.NewGuid().ToString("N"));
        public string Root { get; }
        public SkillDirectory() { Root = Path.Combine(Container, "skill"); Directory.CreateDirectory(Root); }
        public void LinkDirectory(string path, string target)
        {
            SkillValidatorTests.LinkDirectory(path, target);
            _links.Add(path);
        }
        public void Dispose()
        {
            // Remove junctions explicitly without traversing their targets, including dangling links.
            foreach (var path in _links)
            {
                if (!OperatingSystem.IsWindows()) { File.Delete(path); continue; }
                var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var argument in new[] { "/d", "/c", "rmdir", path }) start.ArgumentList.Add(argument);
                using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not remove the test junction.");
                process.WaitForExit();
                Assert.True(process.ExitCode == 0, "Could not remove the test junction: " + process.StandardError.ReadToEnd());
            }
            if (Directory.Exists(Container)) Directory.Delete(Container, recursive: true);
        }
    }
}
