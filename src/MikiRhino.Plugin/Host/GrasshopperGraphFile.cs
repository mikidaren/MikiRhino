using System.Text;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Project.Engines;

namespace MikiRhino.Plugin.Host;

/// <summary>Publishes only compiler archives in the saved Rhino document's workspace.</summary>
internal sealed class GrasshopperGraphFile(string root, string relativePath, string locale)
{
    public string RecoveryPath { get; } = Path.Combine(Path.GetDirectoryName(relativePath.Replace('\\', '/')) ?? "", Guid.NewGuid().ToString("N") + ".ghx.bak");

    // Relative inspection paths use the same workspace guard as compiler exports.
    // Preserve the existing absolute read-only archive contract, with the same link checks.
    internal static string ResolveInspectionPath(string? workspaceRoot, string path, string locale)
    {
        try
        {
            var root = workspaceRoot;
            var relative = path;
            if (Path.IsPathFullyQualified(path))
            {
                root = Path.GetPathRoot(path);
                if (root is null) throw new InvalidDataException();
                relative = path[root.Length..];
            }
            if (string.IsNullOrEmpty(root)) throw new InvalidDataException();
            var resolved = ProjectPath.Resolve(root, relative);
            var extension = Path.GetExtension(resolved);
            if (!extension.Equals(".gh", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".ghx", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException();
            return resolved;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        { throw GhI18n.Error("gh.fileUnavailable", locale); }
    }

    private string Resolve()
    {
        try
        {
            var path = ProjectPath.Resolve(root, relativePath);
            if (!string.Equals(Path.GetExtension(path), ".ghx", StringComparison.OrdinalIgnoreCase) ||
                !Directory.Exists(Path.GetDirectoryName(path))) throw new InvalidDataException();
            return path;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        { throw GhI18n.Error("gh.recipePath", locale); }
    }

    public void RequireNew()
    {
        var path = Resolve();
        if (File.Exists(path) || Directory.Exists(path)) throw GhI18n.Error("gh.recipePath", locale);
    }

    public byte[] Read()
    {
        using var stream = new FileStream(Resolve(), FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > GhxGraphParser.MaximumCharacters) throw GhI18n.Error("gh.archiveTooLarge", locale);
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    public bool Publish(string xml, byte[]? original, Action<string>? deleteBackup = null)
    {
        var path = Resolve();
        var staged = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
        var backup = ProjectPath.Resolve(root, RecoveryPath);
        if (File.Exists(backup)) throw GhI18n.Error("gh.recipePath", locale);
        using (var stream = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            try { stream.Write(Encoding.UTF8.GetBytes(xml)); stream.Flush(true); }
            catch { stream.Close(); File.Delete(staged); throw; }
        }
        try
        {
            if (original is null) { File.Move(staged, Resolve(), false); return true; }
            if (!Read().AsSpan().SequenceEqual(original)) throw GhI18n.Error("gh.documentChanged", locale);
            File.Replace(staged, Resolve(), backup);
        }
        catch (IOException) { throw GhI18n.Error("gh.recipePath", locale); }
        finally { if (File.Exists(staged)) File.Delete(staged); }

        // Replace has committed. A failure checking or releasing the displaced file must retain
        // its recovery path and must not report the new graph as an unsuccessful patch.
        try
        {
            if (!Matches(backup, original))
            {
                File.Replace(backup, Resolve(), null);
                throw GhI18n.Error("gh.documentChanged", locale);
            }
            (deleteBackup ?? File.Delete)(backup);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    public void UndoCreate(string xml)
    {
        var path = Resolve();
        if (!Matches(path, Encoding.UTF8.GetBytes(xml))) throw GhI18n.Error("gh.rollbackFailed", locale);
        File.Delete(path);
    }

    private static bool Matches(string path, byte[] expected)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length != expected.Length) return false;
        var buffer = new byte[8192];
        for (var offset = 0; offset < expected.Length;)
        {
            var count = stream.Read(buffer, 0, Math.Min(buffer.Length, expected.Length - offset));
            if (count == 0 || !buffer.AsSpan(0, count).SequenceEqual(expected.AsSpan(offset, count))) return false;
            offset += count;
        }
        return true;
    }
}
