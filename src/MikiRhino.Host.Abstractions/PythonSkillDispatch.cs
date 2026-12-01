using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions;

/// <summary>Portable validation shared by the native Python skill dispatcher and its contract tests.</summary>
public sealed class PythonSkillDispatch(string rootDirectory, string entryScript, string resolvedEntryScriptPath, bool readOnly)
{
    public const int MaximumScriptCharacters = 262144;
    public const string ArgumentsInitialization = "import json as __miki_json\n__miki_args__ = __miki_json.loads(__miki_args_json__)\n";
    private const int MaximumArgumentBytes = 65536;
    private static readonly Regex DeviceName = new(@"\A(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
    public bool ReadOnly { get; } = readOnly;

    // A local Python script can perform arbitrary destructive geometry edits. Its write gate must not be bypassed by YOLO.
    public ToolDescriptor ToToolDescriptor(string name, string description, JsonElement parameters) =>
        new(name, description, parameters.Clone(), ReadOnly, Destructive: !ReadOnly);

    public string ReadScript(string locale = "en")
    {
        var path = RevalidatePath(locale);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length > MaximumScriptCharacters * 4L) throw HostI18n.Error("host.pythonSkill.invalidScript", locale);
            // Recheck after opening as well: a directory/file replaced with a link since catalog loading is not trusted.
            _ = RevalidatePath(locale);
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
            var buffer = new char[MaximumScriptCharacters + 1];
            var count = reader.ReadBlock(buffer, 0, buffer.Length);
            var code = new string(buffer, 0, count).TrimStart('\ufeff');
            if (count > MaximumScriptCharacters || string.IsNullOrWhiteSpace(code))
                throw HostI18n.Error("host.pythonSkill.invalidScript", locale);
            _ = RevalidatePath(locale);
            return code;
        }
        catch (DecoderFallbackException) { throw HostI18n.Error("host.pythonSkill.invalidScript", locale); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException)
        { throw HostI18n.Error("host.pythonSkill.unsafePath", locale); }
    }

    private string RevalidatePath(string locale)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(rootDirectory) || !Path.IsPathFullyQualified(rootDirectory) ||
                string.IsNullOrWhiteSpace(resolvedEntryScriptPath) || !Path.IsPathFullyQualified(resolvedEntryScriptPath) ||
                string.IsNullOrWhiteSpace(entryScript) || entryScript[0] is '/' or '\\' ||
                entryScript.Any(char.IsControl) || entryScript.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0)
                throw HostI18n.Error("host.pythonSkill.unsafePath", locale);
            var parts = entryScript.Replace('\\', '/').Split('/');
            if (parts.Any(part => part.Length == 0 || part == ".." || (part != "." &&
                    (part.EndsWith(' ') || part.EndsWith('.') || DeviceName.IsMatch(part.Split('.')[0].TrimEnd(' '))))))
                throw HostI18n.Error("host.pythonSkill.unsafePath", locale);
            parts = parts.Where(part => part != ".").ToArray();
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootDirectory));
            var path = Path.GetFullPath(Path.Combine([root, .. parts]));
            // Catalog paths may use either Windows separator spelling. Compare canonical absolute paths.
            var resolved = Path.GetFullPath(resolvedEntryScriptPath);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            if (parts.Length == 0 || !path.StartsWith(prefix, comparison) ||
                !string.Equals(path, resolved, comparison))
                throw HostI18n.Error("host.pythonSkill.unsafePath", locale);
            // Inspect ancestors too, so a symlink above the nominal root cannot escape the catalog boundary.
            for (var directory = new DirectoryInfo(root); directory is not null; directory = directory.Parent)
                RequireRegularPath(directory.FullName, directory: true, locale);
            var current = root;
            for (var index = 0; index < parts.Length; index++)
            {
                current = Path.Combine(current, parts[index]);
                RequireRegularPath(current, directory: index < parts.Length - 1, locale);
            }
            return path;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        { throw HostI18n.Error("host.pythonSkill.unsafePath", locale); }
    }

    private static void RequireRegularPath(string path, bool directory, string locale)
    {
        var attributes = File.GetAttributes(path);
        if (new FileInfo(path).LinkTarget is not null || (attributes & FileAttributes.ReparsePoint) != 0 ||
            ((attributes & FileAttributes.Directory) != 0) != directory)
            throw HostI18n.Error("host.pythonSkill.unsafePath", locale);
    }

    public static string SerializeArguments(JsonElement arguments, string locale = "en")
    {
        if (arguments.ValueKind != JsonValueKind.Object || !UniqueProperties(arguments))
            throw HostI18n.Error("host.pythonSkill.invalidArguments", locale);
        var json = arguments.GetRawText();
        if (Encoding.UTF8.GetByteCount(json) > MaximumArgumentBytes)
            throw HostI18n.Error("host.pythonSkill.invalidArguments", locale);
        return json;
    }

    private static bool UniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array) return value.EnumerateArray().All(UniqueProperties);
        if (value.ValueKind != JsonValueKind.Object) return true;
        var keys = new HashSet<string>(StringComparer.Ordinal);
        return value.EnumerateObject().All(property => keys.Add(property.Name) && UniqueProperties(property.Value));
    }

    public static void RequireReadOnlyUnchanged(bool readOnly, bool mutationObserved, string locale = "en")
    {
        if (readOnly && mutationObserved) throw HostI18n.Error("host.pythonSkill.readOnlyMutation", locale);
    }
}
