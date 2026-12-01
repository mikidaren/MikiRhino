using System.Security.Cryptography;
using System.Text.Json;
using MikiRhino.Tools.Ifc.Models;

namespace MikiRhino.Tools.Ifc.Engines;

public static class IfcProvenanceValidator
{
    public const string LicenseProfile = "OCC-Only-Permissive-LGPL";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly HashSet<string> Licenses = new(StringComparer.Ordinal)
    { "MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "MPL-2.0", "PSF-2.0", "Zlib", "BSL-1.0", "OpenSSL", "Unicode-3.0", "LGPL-2.1-only", "LGPL-2.1-or-later", "LGPL-3.0-only", "LGPL-3.0-or-later" };

    public static IfcRuntimeStatus Validate(string root)
    {
        var available = false;
        try
        {
            root = Path.GetFullPath(root);
            available = Directory.Exists(root);
            if (!available) return new(false, false, "ifc.runtimeMissing");
            RejectLinks(root);
            var manifestPath = Path.Combine(root, "runtime-manifest.json");
            RejectLinks(manifestPath);
            if (!File.Exists(manifestPath) || new FileInfo(manifestPath).Length > 4 * 1024 * 1024) return Invalid();
            var bytes = File.ReadAllBytes(manifestPath);
            var manifest = JsonSerializer.Deserialize<IfcRuntimeManifest>(bytes, JsonOptions);
            if (manifest is null || manifest.SchemaVersion != 1 || string.IsNullOrWhiteSpace(manifest.RuntimeVersion) ||
                manifest.LicenseProfile != LicenseProfile || manifest.GeometryKernels is not { Count: 1 } || manifest.GeometryKernels[0] != "opencascade" ||
                manifest.Files is null || manifest.Files.Count is < 1 or > 50000 ||
                manifest.ForbiddenModules is null || !new[] { "cgal", "manifold" }.All(module => manifest.ForbiddenModules.Contains(module, StringComparer.OrdinalIgnoreCase))) return Invalid();
            var declared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in manifest.Files)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.RelativePath) || !declared.Add(entry.RelativePath) || entry.RelativePath == "runtime-manifest.json" ||
                    !Licenses.Contains(entry.License) || entry.Bytes < 0 || entry.Sha256 is null || entry.Sha256.Length != 64 ||
                    entry.RelativePath.Contains("cgal", StringComparison.OrdinalIgnoreCase) || entry.RelativePath.Contains("manifold", StringComparison.OrdinalIgnoreCase)) return Invalid();
                var path = ResolveInside(root, entry.RelativePath);
                RejectLinks(path);
                using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (input.Length != entry.Bytes || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(input), Convert.FromHexString(entry.Sha256))) return Invalid();
            }
            var pending = new Stack<string>();
            pending.Push(root);
            var fileCount = 0;
            while (pending.TryPop(out var directory))
                foreach (var path in Directory.EnumerateFileSystemEntries(directory))
                {
                    RejectLinks(path);
                    if (Directory.Exists(path)) { pending.Push(path); continue; }
                    var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                    if (relative != "runtime-manifest.json" && (!declared.Contains(relative) || ++fileCount > 50000)) return Invalid();
                }
            if (fileCount != declared.Count) return Invalid();
            var python = ResolveInside(root, manifest.PythonExecutable);
            if (!declared.Contains(manifest.PythonExecutable) || new FileInfo(python).Length == 0) return Invalid();
            var modules = manifest.ModuleSearchPaths ?? ["Lib/site-packages"];
            if (modules.Count is < 1 or > 8) return Invalid();
            var searchPaths = modules.Select(relative => ResolveInside(root, relative)).ToArray();
            if (searchPaths.Any(path => !Directory.Exists(path))) return Invalid();
            return new(true, true, "ifc.runtimeReady", root, python, Convert.ToHexString(SHA256.HashData(bytes)), Array.AsReadOnly(searchPaths));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException or NotSupportedException or FormatException or System.Security.SecurityException)
        { return new(available, false, "ifc.runtimeInvalid"); }
        IfcRuntimeStatus Invalid() => new(available, false, "ifc.runtimeInvalid");
    }

    public static string ResolveInside(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.Length > 4096 || Path.IsPathRooted(relative) || relative.Contains('\\') ||
            relative.Any(c => char.IsControl(c) || "<>:\"|?*".Contains(c)) || relative.Split('/').Any(part => part is "" or "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || Reserved(part)))
            throw new ArgumentException("Invalid runtime relative path.");
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!full.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) throw new ArgumentException("Invalid runtime relative path.");
        return full;
    }

    private static bool Reserved(string part) => new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }
        .Contains(part.Split('.')[0], StringComparer.OrdinalIgnoreCase);

    public static void RejectLinks(string path)
    {
        for (FileSystemInfo? current = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path); current is not null;
            current = current is DirectoryInfo directory ? directory.Parent : ((FileInfo)current).Directory)
            if (current.LinkTarget is not null || (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0))
                throw new IOException("Linked runtime paths are not supported.");
    }
}
