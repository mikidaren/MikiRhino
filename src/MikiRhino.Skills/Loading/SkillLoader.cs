using System.Text;
using MikiRhino.Skills.Model;

namespace MikiRhino.Skills.Loading;

public sealed record SkillLoadResult(IReadOnlyList<SkillDefinition> Skills, IReadOnlyList<SkillValidationError> Errors);

public sealed class SkillLoader
{
    private readonly SkillParser _parser = new();

    public SkillLoadResult Load(string builtInRoot, string? userGlobalRoot = null, string? projectLocalRoot = null) =>
        Load([builtInRoot], userGlobalRoot, projectLocalRoot);

    public SkillLoadResult LoadInstallation(string skillsRoot, string? userGlobalRoot = null, string? projectLocalRoot = null) =>
        Load(new[] { "builtin", "parametric", "packs" }.Select(folder => Path.Combine(skillsRoot, folder)), userGlobalRoot, projectLocalRoot);

    public SkillLoadResult Load(IEnumerable<string> builtInRoots, string? userGlobalRoot = null, string? projectLocalRoot = null)
    {
        ArgumentNullException.ThrowIfNull(builtInRoots);
        var selected = new List<SkillDefinition>();
        var errors = new List<SkillValidationError>();
        var roots = builtInRoots.Select(root => ((string?)root, SkillScope.BuiltIn)).Concat(
            [(userGlobalRoot, SkillScope.UserGlobal), (projectLocalRoot, SkillScope.ProjectLocal)]);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var commands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var previousScope = SkillScope.BuiltIn;
        foreach (var (root, scope) in roots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            if (scope != previousScope) { ids.Clear(); commands.Clear(); previousScope = scope; }
            foreach (var folder in FindFolders(root, errors))
            {
                var path = Path.Combine(folder, "SKILL.md");
                try
                {
                    if (IsLink(folder) || (File.Exists(path) && IsLink(path)))
                    {
                        errors.Add(new("skill.unsafePath", "rootDirectory", path));
                        continue;
                    }
                    if (!File.Exists(path)) continue;
                    var markdown = ReadBounded(path);
                    if (markdown is null) { errors.Add(new("skill.tooLarge", SourcePath: path)); continue; }
                    var parsed = _parser.Parse(markdown, folder, scope);
                    if (!parsed.IsValid) { errors.AddRange(parsed.Errors.Select(error => error with { SourcePath = path })); continue; }
                    var skill = parsed.Skill!;
                    if (ids.Contains(skill.Id) || commands.Contains(skill.SlashCommand))
                    {
                        errors.Add(new("skill.scopeConflict", ids.Contains(skill.Id) ? "id" : "slashCommand", path));
                        continue;
                    }
                    ids.Add(skill.Id);
                    commands.Add(skill.SlashCommand);
                    selected.RemoveAll(previous => previous.Id == skill.Id ||
                        string.Equals(previous.SlashCommand, skill.SlashCommand, StringComparison.OrdinalIgnoreCase));
                    selected.Add(skill);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or DecoderFallbackException or ArgumentException or NotSupportedException)
                {
                    errors.Add(new("skill.readFailed", SourcePath: path));
                }
            }
        }
        return new(Array.AsReadOnly(selected.OrderBy(skill => skill.SlashCommand, StringComparer.Ordinal).ThenBy(skill => skill.Id, StringComparer.Ordinal).ToArray()),
            errors.AsReadOnly());
    }

    private static IReadOnlyList<string> FindFolders(string root, List<SkillValidationError> errors)
    {
        try
        {
            var fullRoot = Path.GetFullPath(root);
            if (!Directory.Exists(fullRoot))
            {
                if (File.Exists(fullRoot)) errors.Add(new("skill.invalidRoot", "rootDirectory", fullRoot));
                return [];
            }
            if (IsLink(fullRoot)) { errors.Add(new("skill.unsafePath", "rootDirectory", fullRoot)); return []; }
            return Directory.GetDirectories(fullRoot).Order(StringComparer.Ordinal).ToArray();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            errors.Add(new("skill.readFailed", "rootDirectory"));
            return [];
        }
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static string? ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > SkillFrontmatterParser.MaxDocumentCharacters * 4L + 3) return null;
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        var text = new StringBuilder();
        var buffer = new char[4096];
        while (true)
        {
            var count = reader.Read(buffer, 0, Math.Min(buffer.Length, SkillFrontmatterParser.MaxDocumentCharacters + 1 - text.Length));
            if (count == 0) return text.ToString();
            text.Append(buffer, 0, count);
            if (text.Length > SkillFrontmatterParser.MaxDocumentCharacters) return null;
        }
    }
}
