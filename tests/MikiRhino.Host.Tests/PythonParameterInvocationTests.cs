using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Plugin.Host;

namespace MikiRhino.Host.Tests;

public sealed class PythonParameterInvocationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "miki-python-parameters-" + Guid.NewGuid().ToString("N"));
    public PythonParameterInvocationTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, true);

    private PythonSkillDispatch Skill(bool readOnly = false)
    {
        var path = Path.Combine(_root, "main.py"); File.WriteAllText(path, "print(1)\n");
        return new(_root, "main.py", path, readOnly);
    }
    private static JsonElement Arguments => JsonSerializer.SerializeToElement(new { depth = 2.5 });

    [Fact]
    public void PinsTheExactReadScriptAndRejectsLaterSourceChanges()
    {
        var skill = Skill(); var initial = PythonParameterInvocation.Prepare(skill, Arguments, null, null, "en");
        Assert.Equal("print(1)\n", initial.Code);
        Assert.Matches("^[0-9a-f]{64}$", initial.ScriptHash);
        Assert.Equal(initial.ScriptHash, PythonParameterInvocation.Prepare(skill, Arguments, null, initial.ScriptHash.ToUpperInvariant(), "en").ScriptHash);
        File.WriteAllText(Path.Combine(_root, "main.py"), "print(2)\n");
        var failure = Assert.Throws<InvalidOperationException>(() => PythonParameterInvocation.Prepare(skill, Arguments, null, initial.ScriptHash, "en"));
        Assert.Equal("host.pythonSkill.invalidArguments", failure.Data["i18nKey"]);
        Assert.DoesNotContain("print(2)", failure.Message);
        Assert.Equal("print(1)\n", initial.Code);
    }

    [Fact]
    public void CopiesTheTrustedReplacementSetAndKeepsArgumentsAsJson()
    {
        var original = Guid.NewGuid(); var ids = new[] { original };
        var prepared = PythonParameterInvocation.Prepare(Skill(), Arguments, ids, null, "en");
        ids[0] = Guid.NewGuid(); Assert.Equal(new[] { original }, prepared.ReplacementIds);
        using var arguments = JsonDocument.Parse(prepared.ArgumentJson);
        Assert.Equal(2.5, arguments.RootElement.GetProperty("depth").GetDouble());
    }

    [Fact]
    public void ReadOnlySkillsCannotReplaceOwnedOutputs()
    {
        var skill = Skill(readOnly: true);
        Assert.Throws<InvalidOperationException>(() => PythonParameterInvocation.Prepare(skill, Arguments, [Guid.NewGuid()], null, "en"));
        Assert.Empty(PythonParameterInvocation.Prepare(skill, Arguments, null, null, "en").ReplacementIds);
    }

    [Fact]
    public void RejectsEmptyDuplicateAndOversizedReplacementSets()
    {
        var skill = Skill(); var id = Guid.NewGuid();
        Assert.Throws<InvalidOperationException>(() => PythonParameterInvocation.Prepare(skill, Arguments, [Guid.Empty], null, "en"));
        Assert.Throws<InvalidOperationException>(() => PythonParameterInvocation.Prepare(skill, Arguments, [id, id], null, "en"));
        Assert.Throws<InvalidOperationException>(() => PythonParameterInvocation.Prepare(skill, Arguments,
            Enumerable.Range(0, 10001).Select(_ => Guid.NewGuid()).ToArray(), null, "en"));
    }
}
