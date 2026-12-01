using System.Text.Json;
using System.Text.RegularExpressions;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Loading;

public sealed class SkillValidator
{
    private const RegexOptions PatternOptions = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex IdPattern = new(@"\A[a-z][a-z0-9]*(?:-[a-z0-9]+)*\z", PatternOptions);
    private static readonly Regex SlashPattern = new(@"\A/[a-z][a-z0-9-]{1,31}\z", PatternOptions);
    private static readonly Regex VersionPattern = new(
        @"\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z",
        PatternOptions);
    private static readonly Regex DevicePattern = new(@"\A(?:CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])\z",
        PatternOptions | RegexOptions.IgnoreCase);

    public SkillValidationResult Validate(SkillDefinition skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        var errors = new List<SkillValidationError>();
        void Reject(string code, string field) => errors.Add(new(code, field));

        if (string.IsNullOrEmpty(skill.Id) || skill.Id.Length > 64 || !IdPattern.IsMatch(skill.Id)) Reject("skill.invalidId", "id");
        if (string.IsNullOrWhiteSpace(skill.Name)) Reject("skill.invalidName", "name");
        if (!IsVersion(skill.Version)) Reject("skill.invalidVersion", "version");
        if (string.IsNullOrEmpty(skill.SlashCommand) || !SlashPattern.IsMatch(skill.SlashCommand)) Reject("skill.invalidSlash", "slashCommand");
        if (string.IsNullOrWhiteSpace(skill.Description)) Reject("skill.invalidDescription", "description");
        if (!Enum.IsDefined(skill.ExecutionMode)) Reject("skill.invalidMode", "executionMode");
        if (!Enum.IsDefined(skill.Scope)) Reject("skill.invalidScope", "scope");
        if (skill.RhinoVersions is null || skill.RhinoVersions.Count == 0 ||
            skill.RhinoVersions.Any(version => version is not ("8" or "9")) ||
            skill.RhinoVersions.Distinct(StringComparer.Ordinal).Count() != skill.RhinoVersions.Count)
            Reject("skill.invalidRhinoVersions", "rhinoVersions");
        if (skill.Tags is null || skill.Tags.Any(string.IsNullOrWhiteSpace) ||
            skill.Tags.Distinct(StringComparer.OrdinalIgnoreCase).Count() != skill.Tags.Count)
            Reject("skill.invalidTags", "tags");
        if (string.IsNullOrWhiteSpace(skill.Category) || skill.Category.Length > 64 || !IdPattern.IsMatch(skill.Category))
            Reject("skill.invalidMetadata", "category");
        if (skill.Tools is null || skill.Tools.Count > 128 || skill.Tools.Any(name => string.IsNullOrWhiteSpace(name) ||
                name.Length > 64 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))) ||
            skill.Tools.Distinct(StringComparer.Ordinal).Count() != skill.Tools.Count)
            Reject("skill.invalidMetadata", "tools");
        if (!TryCloneSchema(skill.Parameters, out var parameters)) Reject("skill.invalidParameters", "parameters");
        if (skill.ParameterMetadata is null || skill.ParameterMetadata.Any(item => item is null))
            Reject("skill.invalidParameters", "parameters");

        var root = ResolveRoot(skill.RootDirectory);
        if (root is null) Reject("skill.invalidRoot", "rootDirectory");
        string? script = null;
        if (skill.EntryScript is not null && root is not null && !TryResolveEntry(root, skill.EntryScript, out script))
            Reject("skill.unsafePath", "entryScript");
        if (errors.Count > 0) return new(null, errors.AsReadOnly());

        return new(skill with
        {
            RootDirectory = root!, ResolvedEntryScriptPath = script, Parameters = parameters,
            NameZh = skill.NameZh ?? "", DescriptionZh = skill.DescriptionZh ?? "",
            RhinoVersions = Array.AsReadOnly(skill.RhinoVersions!.ToArray()),
            Tags = Array.AsReadOnly(skill.Tags!.ToArray()),
            Tools = Array.AsReadOnly(skill.Tools!.ToArray()),
            ParameterMetadata = Array.AsReadOnly(skill.ParameterMetadata!.ToArray()),
        }, Array.Empty<SkillValidationError>());
    }

    private static bool IsVersion(string version)
    {
        if (string.IsNullOrEmpty(version)) return false;
        var match = VersionPattern.Match(version);
        if (!match.Success) return false;
        return !match.Groups[1].Success || match.Groups[1].Value.Split('.').All(part =>
            part.Length == 1 || part[0] != '0' || !part.All(character => character is >= '0' and <= '9'));
    }

    private static bool TryCloneSchema(JsonElement value, out JsonElement schema)
    {
        schema = default;
        try
        {
            if (value.ValueKind != JsonValueKind.Object) return false;
            if (value.TryGetProperty("type", out var type) && (type.ValueKind != JsonValueKind.String || type.GetString() != "object")) return false;
            if (value.TryGetProperty("properties", out var properties) && properties.ValueKind != JsonValueKind.Object) return false;
            if (value.TryGetProperty("required", out var required) && (required.ValueKind != JsonValueKind.Array ||
                required.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.String))) return false;
            schema = value.Clone();
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    private static string? ResolveRoot(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Any(char.IsControl)) return null;
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
            if (!TryInspectPath(root, out var attributes) ||
                (attributes.HasValue && (attributes.Value & FileAttributes.Directory) == 0)) return null;
            return root;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        { return null; }
    }

    private static bool TryResolveEntry(string root, string entry, out string? resolved)
    {
        resolved = null;
        if (string.IsNullOrWhiteSpace(entry) || entry[0] is '/' or '\\' || entry.Any(char.IsControl) ||
            entry.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0) return false;
        var parts = entry.Replace('\\', '/').Split('/');
        if (parts.Any(part => part.Length == 0 || part == ".." || (part != "." &&
                (part.EndsWith(' ') || part.EndsWith('.') || DevicePattern.IsMatch(part.Split('.')[0].TrimEnd(' ')))))) return false;
        parts = parts.Where(part => part != ".").ToArray();
        if (parts.Length == 0) return false;
        try
        {
            var path = Path.GetFullPath(Path.Combine([root, .. parts]));
            var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!path.StartsWith(prefix, comparison)) return false;
            var current = root;
            for (var index = 0; index < parts.Length; index++)
            {
                current = Path.Combine(current, parts[index]);
                if (!TryInspectPath(current, out var attributes)) return false;
                if (attributes.HasValue)
                {
                    var directory = (attributes.Value & FileAttributes.Directory) != 0;
                    if (directory != (index < parts.Length - 1)) return false;
                }
            }
            resolved = path;
            return true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        { return false; }
    }

    // Inspect links themselves before checking existence: dangling links must also be rejected.
    private static bool TryInspectPath(string path, out FileAttributes? attributes)
    {
        attributes = null;
        try
        {
            if (new FileInfo(path).LinkTarget is not null) return false;
            attributes = File.GetAttributes(path);
            return (attributes.Value & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }
}
