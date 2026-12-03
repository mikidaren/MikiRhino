using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Serialization;

namespace MikiRhino.Plugin.Host;

/// <summary>Public GH scripting contracts only; this file is also compiled into portable contract tests.</summary>
internal sealed class GrasshopperScriptSource
{
    private readonly Func<string> _read;
    private readonly Action<string> _write;
    private readonly Func<string?> _additional;
    private readonly Func<string?> _usings;
    private readonly string? _languageDirective;
    private readonly bool _modern;
    private readonly string _locale;
    private static readonly Regex Directive = new(@"\A(?:#\s*!\s*python\s*(?:2|3)|//\s*#\s*!\s*csharp)\s*\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private GrasshopperScriptSource(Func<string> read, Action<string> write, string kind, string locale,
        bool modern = false, string? languageDirective = null, Func<string?>? additional = null, Func<string?>? usings = null)
    {
        _read = read; _write = write; Kind = kind; _locale = locale; _modern = modern;
        _languageDirective = languageDirective; _additional = additional ?? (() => null); _usings = usings ?? (() => null);
    }

    public string Kind { get; }
    public string Code => Bounded(_read());
    public string? AdditionalCode => _additional() is { } value ? Bounded(value) : null;
    public string? UsingCode => _usings() is { } value ? Bounded(value) : null;
    public string SourceHash => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        GhOutputBudget.Serialize(new { Kind, Code, AdditionalCode, UsingCode }, new JsonSerializerOptions(), _locale)))).ToLowerInvariant();

    public string Prepare(string requested)
    {
        if (requested.Length > 262144 || requested.Contains('\0')) throw GhI18n.Error("gh.invalidArguments", _locale);
        if (!_modern) return requested;
        var oldDirective = FirstDirective(Code) ?? _languageDirective;
        var newDirective = FirstDirective(requested);
        if (oldDirective is null && newDirective is null || oldDirective is not null && newDirective is not null &&
            Language(oldDirective) != Language(newDirective)) throw GhI18n.Error("gh.script.language", _locale);
        // Rhino 8 before SR34 can lose the language when SetSource omits this first line (RH-96540).
        return Bounded(newDirective is null ? oldDirective + "\n" + requested : requested);
    }

    public void WritePrepared(string code) => _write(code);
    private string Bounded(string value) => new GhOutputBudget(_locale).Text(value, GhOutputBudget.MaximumSourceCharacters);

    public static GrasshopperScriptSource Open(object component, string locale = "en", bool newPython3 = false)
    {
        var types = Ancestors(component.GetType()).Select(type => type.FullName).ToArray();
        if (types.Contains("GhPython.Component.ScriptingAncestorComponent", StringComparer.Ordinal))
        {
            var code = Writable(component.GetType(), "Code", locale);
            if (component.GetType().GetProperty("HiddenCodeInput")?.GetValue(component) is not true)
                throw GhI18n.Error("gh.script.unsupported", locale);
            return new(() => (string?)code.GetValue(component) ?? "", value => code.SetValue(component, value), "legacy-python", locale);
        }
        if (types.Contains("ScriptComponents.Component_CSNET_Script", StringComparer.Ordinal))
        {
            var source = component.GetType().GetProperty("ScriptSource")?.GetValue(component)
                ?? throw GhI18n.Error("gh.script.unsupported", locale);
            var code = Writable(source.GetType(), "ScriptCode", locale);
            return new(() => (string?)code.GetValue(source) ?? "", value => code.SetValue(source, value), "legacy-csharp-body", locale,
                additional: () => source.GetType().GetProperty("AdditionalCode")?.GetValue(source) as string,
                usings: () => source.GetType().GetProperty("UsingCode")?.GetValue(source) as string);
        }
        var contract = component.GetType().GetInterfaces().SingleOrDefault(type => type.Name == "IScriptComponent" &&
            type.Namespace?.StartsWith("RhinoCodePluginGH", StringComparison.Ordinal) == true);
        var knownModern = new[] { "Python3Component", "IronPython2Component", "CSharpComponent", "ScriptComponent" }
            .FirstOrDefault(name => Ancestors(component.GetType()).Any(type => type.Name == name &&
                type.Namespace?.StartsWith("RhinoCodePluginGH.", StringComparison.Ordinal) == true));
        if (knownModern is null && contract is null) throw GhI18n.Error("gh.script.unsupported", locale);
        var directive = knownModern switch
        {
            "Python3Component" => "#! python 3", "IronPython2Component" => "#! python 2", "CSharpComponent" => "// #! csharp", _ => null
        };
        // The catalog has already selected Python 3 when populating a brand-new graph.
        // Unified RhinoCode components may not expose a language-specific CLR class.
        if (newPython3)
        {
            if (directive is not null && Language(directive) != "python3")
                throw GhI18n.Error("gh.script.language", locale);
            directive = "#! python 3";
        }
        var getter = component.GetType().GetMethod("TryGetSource", [typeof(string).MakeByRefType()]);
        var setter = component.GetType().GetMethod("SetSource", [typeof(string)]);
        if (getter is not null && getter.ReturnType == typeof(bool) && setter is not null)
            return new(() =>
            {
                object?[] values = [null];
                if (getter.Invoke(component, values) is true && values[0] is string code) return code;
                // Only a freshly created component may have no readable source yet.
                // Existing scripts must remain fail-closed to protect source-hash checks.
                if (newPython3 && values[0] is null or "") return "";
                throw GhI18n.Error("gh.script.unsupported", locale);
            }, code =>
            {
                if (setter.Invoke(component, [code]) is false) throw GhI18n.Error("gh.script.unsupported", locale);
            }, "rhinocode-source", locale, modern: true, languageDirective: directive);
        if (contract is null) throw GhI18n.Error("gh.script.unsupported", locale);
        var text = Writable(contract, "Text", locale);
        return new(() => (string?)text.GetValue(component) ?? "", code => text.SetValue(component, code),
            "rhinocode-source", locale, modern: true, languageDirective: directive);
    }

    private static PropertyInfo Writable(Type type, string name, string locale)
    {
        var property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
        return property is { PropertyType: var valueType, GetMethod.IsPublic: true, SetMethod.IsPublic: true } && valueType == typeof(string)
            ? property : throw GhI18n.Error("gh.script.unsupported", locale);
    }

    private static IEnumerable<Type> Ancestors(Type type)
    {
        for (Type? current = type; current is not null; current = current.BaseType) yield return current;
    }

    private static string? FirstDirective(string code)
    {
        var first = code.Split('\n', 2)[0].TrimStart('\ufeff').Trim();
        return Directive.IsMatch(first) ? first : null;
    }

    private static string Language(string directive) => directive.Contains("csharp", StringComparison.OrdinalIgnoreCase)
        ? "csharp" : directive.Contains('2') ? "python2" : "python3";
}
