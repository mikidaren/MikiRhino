using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Plugin.Host;

internal sealed record PreparedPythonParameterInvocation(string Code, string ArgumentJson, string ScriptHash, Guid[] ReplacementIds);

internal static class PythonParameterInvocation
{
    internal const int MaximumReplacementIds = 10000;
    internal static PreparedPythonParameterInvocation Prepare(PythonSkillDispatch skill, JsonElement arguments,
        IReadOnlyList<Guid>? replacementIds, string? expectedScriptHash, string locale)
    {
        var argumentJson = PythonSkillDispatch.SerializeArguments(arguments, locale);
        var code = skill.ReadScript(locale);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code))).ToLowerInvariant();
        if (expectedScriptHash is not null && !string.Equals(hash, expectedScriptHash, StringComparison.OrdinalIgnoreCase))
            throw HostI18n.Error("host.pythonSkill.invalidArguments", locale);
        var ids = replacementIds?.ToArray() ?? [];
        if (ids.Length > MaximumReplacementIds || ids.Any(id => id == Guid.Empty) || ids.Distinct().Count() != ids.Length || skill.ReadOnly && ids.Length != 0)
            throw HostI18n.Error("host.pythonSkill.invalidArguments", locale);
        return new(code, argumentJson, hash, ids);
    }
}
