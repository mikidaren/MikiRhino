using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Core.Security;
using MikiRhino.McpServer.Localization;

namespace MikiRhino.McpServer;

public static class McpBridgeDiscovery
{
    private const int MaximumBytes = 64 * 1024;
    private const UnixFileMode PrivateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    { WriteIndented = true, MaxDepth = 8, PropertyNameCaseInsensitive = false };
    public static string DefaultPath => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MikiRhino", "mcp-bridge.json")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "miki-rhino", "mcp-bridge.json");

    public static void Write(McpBridgeDescriptor descriptor, string? path = null)
    {
        lock (Sync)
        {
            string? temporary = null;
            var stage = "validate";
            try
            {
                Validate(descriptor);
                stage = "path";
                path = SafePath(path);
                using var ownership = OwnPath(path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                _ = SafePath(path);
                temporary = Path.Combine(Path.GetDirectoryName(path)!, $".mcp-bridge-{Guid.NewGuid():N}.tmp");
                var bytes = JsonSerializer.SerializeToUtf8Bytes(descriptor, Json);
                if (bytes.Length > MaximumBytes) throw McpI18n.Error("mcp.discoveryInvalid");
                // Permissions are applied at creation, before even the first credential byte is written.
                stage = "create";
                using (var stream = CreatePrivate(temporary))
                {
                    stage = "write";
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }
                stage = "path";
                _ = SafePath(path);
                _ = SafePath(temporary);
                stage = "move";
                try { File.Move(temporary, path, overwrite: true); }
                catch (Exception error) when (OperatingSystem.IsWindows() && McpBridgeWindowsPublication.IsOpenFileConflict(error))
                {
                    stage = "windows.path";
                    _ = SafePath(path);
                    _ = SafePath(temporary);
                    stage = "windows.rename";
                    McpBridgeWindowsPublication.Replace(temporary, path);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException)
            {
                // Only fixed stage identifiers and numeric error codes survive. Native exceptions
                // can contain filenames; never retain them as InnerException or diagnostic text.
                var failureStage = error.Data["discoveryStage"] as string ?? stage;
                var failure = new InvalidOperationException(McpI18n.Text("mcp.discoveryWriteFailed", "en", failureStage, error.HResult));
                failure.Data["i18nKey"] = "mcp.discoveryWriteFailed";
                failure.Data["discoveryStage"] = failureStage;
                failure.Data["hResult"] = error.HResult;
                throw failure;
            }
            finally
            {
                if (temporary is not null)
                    try { _ = SafePath(temporary); File.Delete(temporary); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException) { }
            }
        }
    }

    public static McpBridgeDescriptor? TryReadLive(string? path = null, Func<int, bool>? isPidAlive = null)
    {
        lock (Sync)
        {
            try
            {
                path = SafePath(path);
                using var ownership = OwnPath(path);
                var descriptor = Read(path);
                if (descriptor is null || (isPidAlive ?? IsAlive)(descriptor.Pid)) return descriptor;
                ClearMatching(descriptor.Pid, descriptor.Token, path);
                return null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { return null; }
        }
    }

    public static void Clear(int? onlyIfPid = null, string? path = null) => ClearMatching(onlyIfPid, null, path);

    internal static void ClearMatching(int? pid, string? token, string? path)
    {
        lock (Sync)
        {
            try
            {
                path = SafePath(path);
                using var ownership = OwnPath(path);
                if (pid is not null || token is not null)
                {
                    var descriptor = Read(path);
                    if (descriptor is null || pid is not null && descriptor.Pid != pid || token is not null && descriptor.Token != token) return;
                }
                _ = SafePath(path);
                File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { }
        }
    }

    private static McpBridgeDescriptor? Read(string? path)
    {
        try
        {
            path = SafePath(path);
            if (OperatingSystem.IsWindows() ? !IsPrivateWindows(path) : File.GetUnixFileMode(path) != PrivateMode) return null;
            var info = new FileInfo(path);
            if (info.Length is <= 0 or > MaximumBytes || (info.Attributes & (FileAttributes.Directory | FileAttributes.Device)) != 0) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            _ = SafePath(path);
            if (stream.Length is <= 0 or > MaximumBytes) return null;
            var bytes = new byte[MaximumBytes + 1];
            var length = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            if (length > MaximumBytes) return null;
            using var json = JsonDocument.Parse(bytes.AsMemory(0, length), new JsonDocumentOptions { MaxDepth = 8 });
            if (json.RootElement.ValueKind != JsonValueKind.Object || json.RootElement.EnumerateObject().GroupBy(p => p.Name).Any(g => g.Count() != 1) ||
                new[] { "schemaVersion", "product", "version", "pid", "rhinoVersion", "endpointUrl", "authScheme", "token", "activeDocumentName", "activeDocumentSerial", "capabilities", "updatedAtUtc" }
                    .Any(name => !json.RootElement.TryGetProperty(name, out _))) return null;
            var descriptor = json.RootElement.Deserialize<McpBridgeDescriptor>(Json);
            Validate(descriptor);
            return descriptor;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or JsonException or InvalidOperationException) { return null; }
    }

    private static void Validate(McpBridgeDescriptor? descriptor)
    {
        if (descriptor is null || descriptor.SchemaVersion != 1 || descriptor.Product != "MikiRhino" || descriptor.AuthScheme != "Bearer" ||
            descriptor.Pid <= 0 || string.IsNullOrWhiteSpace(descriptor.Token) || descriptor.Token.Length > 4096 || descriptor.Token.Any(char.IsWhiteSpace) ||
            descriptor.Token.Any(char.IsControl) || descriptor.Version is null || descriptor.RhinoVersion is null || descriptor.ActiveDocumentName is null || descriptor.Capabilities is null ||
            descriptor.Capabilities.Count > 64 || descriptor.Capabilities.Any(string.IsNullOrWhiteSpace)) throw McpI18n.Error("mcp.discoveryInvalid");
        _ = LocalBridgeEndpoint.Validate(descriptor.EndpointUrl);
    }

    // Check every component, including dangling links. No file contents are used before this check.
    private static string SafePath(string? path)
    {
        var full = Path.GetFullPath(path ?? DefaultPath);
        for (var part = full; !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
        {
            var info = new FileInfo(part);
            if (info.LinkTarget is not null || info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0 ||
                Directory.Exists(part) && (File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw McpI18n.Error("mcp.discoveryInvalid");
        }
        return full;
    }

    private static bool IsAlive(int pid)
    {
        try { using var process = Process.GetProcessById(pid); return !process.HasExited; }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    // Coordinate publication and compare-and-clear across Rhino processes using the same path.
    // The lock contains no credential and disappears when its last process handle closes.
    private static IDisposable OwnPath(string path)
    {
        var canonical = OperatingSystem.IsWindows() ? path.ToUpperInvariant() : path;
        var mutex = new Mutex(false, "MikiRhino-McpBridge-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))));
        try
        {
            try { if (!mutex.WaitOne(TimeSpan.FromSeconds(2))) throw McpI18n.Error("mcp.discoveryInvalid"); }
            catch (AbandonedMutexException) { /* The previous writer exited; atomic replacement preserves the last complete file. */ }
            return new Ownership(mutex);
        }
        catch { mutex.Dispose(); throw; }
    }

    private sealed class Ownership(Mutex mutex) : IDisposable
    {
        public void Dispose() { mutex.ReleaseMutex(); mutex.Dispose(); }
    }

    private static FileStream CreatePrivate(string path) => OperatingSystem.IsWindows() ? CreatePrivateWindows(path) :
        new FileStream(path, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None,
            Options = FileOptions.WriteThrough, UnixCreateMode = PrivateMode });

    [SupportedOSPlatform("windows")]
    private static FileStream CreatePrivateWindows(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw McpI18n.Error("mcp.discoveryInvalid");
        var security = new FileSecurity();
        security.SetOwner(user);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
        return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.WriteThrough, security);
    }

    [SupportedOSPlatform("windows")]
    private static bool IsPrivateWindows(string path)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new FileInfo(path).GetAccessControl(AccessControlSections.Access | AccessControlSections.Owner);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier));
        return security.AreAccessRulesProtected && identity.User?.Equals(security.GetOwner(typeof(SecurityIdentifier))) == true &&
            rules.Count == 1 && rules[0] is FileSystemAccessRule rule && !rule.IsInherited &&
            rule.IdentityReference.Equals(identity.User) && rule.AccessControlType == AccessControlType.Allow && rule.FileSystemRights == FileSystemRights.FullControl;
    }
}
