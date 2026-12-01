using System.Text;
using System.Text.Json;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.Host.Tests;

public sealed class PythonSkillDispatchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "miki-python-dispatch-" + Guid.NewGuid().ToString("N"));

    public PythonSkillDispatchTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Theory]
    [InlineData("scripts/main.py")]
    [InlineData("scripts\\main.py")]
    public void ValidNestedEntryIsReadWithStrictUtf8(string entry)
    {
        var path = Write("scripts/main.py", "print(__miki_args__['label'])\n# 文本");
        foreach (var resolved in new[] { path, Path.GetFullPath(path), path.Replace('\\', '/') }.Distinct())
        {
            var skill = new PythonSkillDispatch(_root, entry, resolved, readOnly: true);
            Assert.Equal("print(__miki_args__['label'])\n# 文本", skill.ReadScript());
        }
    }

    [Fact]
    public void ResolvedEntryMustRemainFullyQualified()
    {
        _ = Write("main.py", "pass");
        AssertKey("host.pythonSkill.unsafePath", () => new PythonSkillDispatch(_root, "main.py", "main.py", true).ReadScript());
    }

    [Theory]
    [InlineData("../escape.py")]
    [InlineData("scripts/../../escape.py")]
    [InlineData("/tmp/escape.py")]
    [InlineData("\\\\server\\share\\escape.py")]
    [InlineData("C:\\escape.py")]
    [InlineData("scripts\\..\\escape.py")]
    [InlineData("scripts/main.py:stream")]
    [InlineData("scripts/NUL.py")]
    [InlineData("scripts/main.py ")]
    public void RejectsUnsafeCrossPlatformEntryPaths(string entry)
    {
        var path = Write("scripts/main.py", "pass");
        AssertKey("host.pythonSkill.unsafePath", () => new PythonSkillDispatch(_root, entry, path, true).ReadScript());
    }

    [Fact]
    public void RejectsResolvedPathOutsideRootEvenWithSharedPrefix()
    {
        var path = Write("main.py", "pass");
        AssertKey("host.pythonSkill.unsafePath", () =>
            new PythonSkillDispatch(_root, "main.py", _root + "-other/main.py", true).ReadScript());
        AssertKey("host.pythonSkill.unsafePath", () =>
            new PythonSkillDispatch(_root, "main.py", Path.Combine(_root, "other.py"), true).ReadScript());
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void FileDeletedSinceCatalogValidationIsRejectedAtDispatch()
    {
        var path = Write("main.py", "pass");
        var skill = new PythonSkillDispatch(_root, "main.py", path, true);
        File.Delete(path);
        AssertKey("host.pythonSkill.unsafePath", () => skill.ReadScript());
    }

    [Fact]
    public void LinkInsertedAfterCatalogValidationIsRejected()
    {
        var path = Write("scripts/main.py", "pass");
        var other = Write("other/main.py", "print('unexpected')");
        var skill = new PythonSkillDispatch(_root, "scripts/main.py", path, true);
        if (OperatingSystem.IsWindows())
        {
            // Junctions exercise Windows reparse-point rejection without Developer Mode or symlink privileges.
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
            CreateDirectoryLink(Path.GetDirectoryName(path)!, Path.GetDirectoryName(other)!);
            try { AssertKey("host.pythonSkill.unsafePath", () => skill.ReadScript()); }
            finally { Directory.Delete(Path.GetDirectoryName(path)!); }
        }
        else
        {
            File.Delete(path);
            File.CreateSymbolicLink(path, other);
            AssertKey("host.pythonSkill.unsafePath", () => skill.ReadScript());
        }
    }

    [Fact]
    public void RejectsLinkedParentDirectoryAndRootAncestor()
    {
        var real = Path.Combine(_root, "real");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "main.py"), "pass");
        var link = Path.Combine(_root, "linked");
        CreateDirectoryLink(link, real);
        try
        {
            AssertKey("host.pythonSkill.unsafePath", () => new PythonSkillDispatch(_root, "linked/main.py", Path.Combine(link, "main.py"), true).ReadScript());
            AssertKey("host.pythonSkill.unsafePath", () => new PythonSkillDispatch(link, "main.py", Path.Combine(link, "main.py"), true).ReadScript());
        }
        finally { Directory.Delete(link); }
    }

    [Fact]
    public void RejectsOversizedAndInvalidUtf8Scripts()
    {
        var path = Write("main.py", new string('x', PythonSkillDispatch.MaximumScriptCharacters + 1));
        AssertKey("host.pythonSkill.invalidScript", () => new PythonSkillDispatch(_root, "main.py", path, true).ReadScript());
        File.WriteAllBytes(path, [0xc3, 0x28]);
        AssertKey("host.pythonSkill.invalidScript", () => new PythonSkillDispatch(_root, "main.py", path, true).ReadScript());
    }

    [Fact]
    public void ArgumentsStayJsonAndAreParsedIntoAPythonDictionaryWithoutInterpolation()
    {
        using var document = JsonDocument.Parse("""{"enabled":true,"nothing":null,"values":[1,2.5,false],"nested":{"label":"'); import os; #\n文本"}}""");
        var payload = PythonSkillDispatch.SerializeArguments(document.RootElement);
        using var roundTrip = JsonDocument.Parse(payload);
        Assert.True(roundTrip.RootElement.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, roundTrip.RootElement.GetProperty("nothing").ValueKind);
        Assert.Equal(2.5, roundTrip.RootElement.GetProperty("values")[1].GetDouble());
        Assert.Equal("'); import os; #\n文本", roundTrip.RootElement.GetProperty("nested").GetProperty("label").GetString());
        Assert.Equal("import json as __miki_json\n__miki_args__ = __miki_json.loads(__miki_args_json__)\n", PythonSkillDispatch.ArgumentsInitialization);
        Assert.DoesNotContain("import os", PythonSkillDispatch.ArgumentsInitialization);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"x\":1,\"x\":2}")]
    [InlineData("{\"x\":{\"y\":1,\"y\":2}}")]
    public void RejectsNonDictionaryAndDuplicateArguments(string json)
    {
        using var document = JsonDocument.Parse(json);
        AssertKey("host.pythonSkill.invalidArguments", () => PythonSkillDispatch.SerializeArguments(document.RootElement));
    }

    [Fact]
    public void RejectsOversizedArgumentPayload()
    {
        var arguments = JsonSerializer.SerializeToElement(new { text = new string('x', 65536) });
        AssertKey("host.pythonSkill.invalidArguments", () => PythonSkillDispatch.SerializeArguments(arguments));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ToolClassificationPreservesReadOnlyAndProtectsArbitraryWrites(bool readOnly, bool destructive)
    {
        var path = Write("main.py", "pass");
        var skill = new PythonSkillDispatch(_root, "main.py", path, readOnly);
        var parameters = JsonSerializer.SerializeToElement(new { type = "object", properties = new { } });
        var descriptor = skill.ToToolDescriptor("skill_test", "Test skill", parameters);
        Assert.Equal(readOnly, descriptor.ReadOnly);
        Assert.Equal(destructive, descriptor.Destructive);
    }

    [Fact]
    public void ReadOnlyMutationMustFailBeforeTransactionCommit()
    {
        PythonSkillDispatch.RequireReadOnlyUnchanged(readOnly: true, mutationObserved: false);
        PythonSkillDispatch.RequireReadOnlyUnchanged(readOnly: false, mutationObserved: true);
        AssertKey("host.pythonSkill.readOnlyMutation", () => PythonSkillDispatch.RequireReadOnlyUnchanged(readOnly: true, mutationObserved: true));
    }

    private string Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new UTF8Encoding(false, true));
        return path;
    }

    private static void CreateDirectoryLink(string link, string real)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, real); return; }
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, real }, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private static void AssertKey(string key, Action action)
    {
        var error = Assert.Throws<InvalidOperationException>(action);
        Assert.Equal(key, error.Data["i18nKey"]);
    }
}
