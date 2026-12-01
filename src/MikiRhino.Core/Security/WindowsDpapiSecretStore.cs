using System.Security.Cryptography;
using System.Text;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Security;

public sealed class WindowsDpapiSecretStore : ISecretStore
{
    private readonly string directory;
    public WindowsDpapiSecretStore(string directory)
    {
        try { this.directory = Path.GetFullPath(directory); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        { throw I18nCatalog.Error("secret.storageFailed"); }
    }

    public async Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw WindowsOnly();
        var (path, entropy) = Location(profileKey);
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            using var encrypted = new MemoryStream();
            await file.CopyToAsync(encrypted, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var plaintext = ProtectedData.Unprotect(encrypted.ToArray(), entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plaintext); }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { throw I18nCatalog.Error("secret.storageFailed"); }
    }

    public async Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw WindowsOnly();
        var (path, entropy) = Location(profileKey);
        if (string.IsNullOrWhiteSpace(secret)) throw I18nCatalog.Error("secret.invalidValue");
        var plaintext = Encoding.UTF8.GetBytes(secret);
        string? temporary = null;
        try
        {
            try
            {
                var encrypted = ProtectedData.Protect(plaintext, entropy, DataProtectionScope.CurrentUser);
                cancellationToken.ThrowIfCancellationRequested();
                Directory.CreateDirectory(directory);
                temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
                await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 4096, FileOptions.Asynchronous))
                {
                    await file.WriteAsync(encrypted, cancellationToken);
                    await file.FlushAsync(cancellationToken);
                    file.Flush(flushToDisk: true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
            }
            finally { if (temporary is not null) File.Delete(temporary); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
        { throw I18nCatalog.Error("secret.storageFailed"); }
        finally { CryptographicOperations.ZeroMemory(plaintext); }
    }

    public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw WindowsOnly();
        var (path, _) = Location(profileKey);
        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { return Task.CompletedTask; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw I18nCatalog.Error("secret.storageFailed"); }
        return Task.CompletedTask;
    }

    private (string Path, byte[] Entropy) Location(string profileKey)
    {
        if (string.IsNullOrWhiteSpace(profileKey) || profileKey.Any(char.IsControl))
            throw I18nCatalog.Error("secret.invalidProfile");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(profileKey));
        return (Path.Combine(directory, Convert.ToHexString(hash) + ".bin"), hash);
    }

    private static PlatformNotSupportedException WindowsOnly()
    {
        var error = new PlatformNotSupportedException(I18nCatalog.Get("secret.windowsOnly"));
        error.Data["i18nKey"] = "secret.windowsOnly";
        return error;
    }
}
