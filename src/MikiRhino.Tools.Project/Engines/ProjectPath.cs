using System.Text.RegularExpressions;

namespace MikiRhino.Tools.Project.Engines;

public static partial class ProjectPath
{
    public static string Resolve(string root, string relativePath)
    {
        if (!Path.IsPathFullyQualified(root) || root.Replace('\\', '/').StartsWith("//", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(relativePath) || relativePath.Length > 2048)
            throw Invalid();
        var parts = relativePath.Replace('\\', '/').Split('/');
        var current = Path.GetFullPath(root);
        for (var dir = new DirectoryInfo(current); dir != null; dir = dir.Parent)
            RejectLink(dir);
        foreach (var part in parts)
        {
            if (part.Length is 0 or > 255 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.Any(c => c < 32 || "<>:\"|?*".Contains(c)) || DeviceName().IsMatch(part))
                throw Invalid();
            current = Path.Combine(current, part);
            RejectLink(new FileInfo(current));
        }
        return current;
    }

    private static void RejectLink(FileSystemInfo entry)
    {
        if (entry.LinkTarget != null || entry.Attributes != (FileAttributes)(-1) && entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw Invalid();
    }

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DeviceName();
    internal static InvalidDataException Invalid() => new("project.invalidPath");
}
