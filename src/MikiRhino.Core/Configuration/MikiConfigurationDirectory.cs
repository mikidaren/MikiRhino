namespace MikiRhino.Core.Configuration;

public static class MikiConfigurationDirectory
{
    public static bool TryEnsureExists(string? userProfile = null)
    {
        try
        {
            var profile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(profile)) return false;
            var directory = Path.GetFullPath(Path.Combine(profile, ".config", "miki-rhino"));
            var parts = new Stack<string>();
            for (var part = directory; !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part)) parts.Push(part);
            foreach (var part in parts)
            {
                var info = new DirectoryInfo(part);
                if (info.LinkTarget is not null || File.Exists(part) || info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                Directory.CreateDirectory(part);
                info.Refresh();
                if (info.LinkTarget is not null || !info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        { return false; }
    }
}
