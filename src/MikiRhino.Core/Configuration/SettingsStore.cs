using System.Collections.Concurrent;
using System.Text.Json;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Configuration;

public sealed class SettingsStore
{
    private readonly string path;
    private readonly SemaphoreSlim saveLock;
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> SaveLocks = new(
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public SettingsStore(string path)
    {
        try { this.path = Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        { throw I18nCatalog.Error("settings.invalid"); }
        saveLock = SaveLocks.GetOrAdd(this.path, _ => new SemaphoreSlim(1, 1));
    }

    public async Task<WorkspaceSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, FileOptions.Asynchronous);
            var settings = await JsonSerializer.DeserializeAsync<WorkspaceSettings>(stream, JsonOptions, cancellationToken);
            Validate(settings);
            return settings!;
        }
        catch (FileNotFoundException) { return new WorkspaceSettings(); }
        catch (DirectoryNotFoundException) { return new WorkspaceSettings(); }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        { throw I18nCatalog.Error("settings.invalid"); }
    }

    public async Task SaveAsync(WorkspaceSettings settings, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Validate(settings);
        await saveLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var processLock = await AcquireProcessLockAsync(cancellationToken).ConfigureAwait(false);
            // A panel may still hold settings read before the first-run toolbar appeared.
            if (!settings.ToolbarInitialized)
            {
                try
                {
                    if ((await LoadAsync(cancellationToken).ConfigureAwait(false)).ToolbarInitialized)
                        settings = settings with { ToolbarInitialized = true };
                }
                catch (InvalidOperationException) { /* Saving can still replace an invalid settings file. */ }
            }
            await WriteAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally { saveLock.Release(); }
    }

    public async Task MarkToolbarInitializedAsync(CancellationToken cancellationToken = default)
    {
        await saveLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var processLock = await AcquireProcessLockAsync(cancellationToken).ConfigureAwait(false);
            // Update the latest file, not the snapshot read while Rhino was starting.
            var settings = await LoadAsync(cancellationToken).ConfigureAwait(false);
            if (!settings.ToolbarInitialized)
                await WriteAsync(settings with { ToolbarInitialized = true }, cancellationToken).ConfigureAwait(false);
        }
        finally { saveLock.Release(); }
    }

    private async Task<FileStream> AcquireProcessLockAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var directory = Path.Combine(Path.GetDirectoryName(path)!, ".locks");
            Directory.CreateDirectory(directory);
            var lockPath = Path.Combine(directory, Path.GetFileName(path) + ".lock");
            // Keep this file after releasing it: deleting it can give concurrent waiters different locks.
            for (var attempt = 0; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try { return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException error) when (IsLockContention(error) && attempt < 100)
                { await Task.Delay(50, cancellationToken).ConfigureAwait(false); }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { throw I18nCatalog.Error("settings.writeFailed"); }
    }

    private static bool IsLockContention(IOException error) => OperatingSystem.IsWindows()
        ? (error.HResult & 0xffff) is 32 or 33 // ERROR_SHARING_VIOLATION / ERROR_LOCK_VIOLATION
        : error.HResult == (OperatingSystem.IsMacOS() ? 35 : 11); // EWOULDBLOCK

    private async Task WriteAsync(WorkspaceSettings settings, CancellationToken cancellationToken)
    {
        string? temporary = null;
        try
        {
            try
            {
                var directory = Path.GetDirectoryName(path)!;
                Directory.CreateDirectory(directory);
                temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
                await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 4096, FileOptions.Asynchronous))
                {
                    await JsonSerializer.SerializeAsync(stream, settings, JsonOptions, cancellationToken);
                    await stream.FlushAsync(cancellationToken);
                    stream.Flush(flushToDisk: true);
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, path, overwrite: true);
            }
            finally { if (temporary is not null) File.Delete(temporary); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        { throw I18nCatalog.Error("settings.writeFailed"); }
    }

    private static void Validate(WorkspaceSettings? settings)
    {
        if (settings?.Endpoint is null || settings.Locale is not ("en" or "zh-CN"))
            throw I18nCatalog.Error("settings.invalid");
        if (settings.MagpieModelSourceFingerprint is { } source && (source.Length != 64 || !source.All(Uri.IsHexDigit)))
            throw I18nCatalog.Error("settings.invalid");
        settings.OAuthProfile?.Validate();
        if (settings.OAuthApiBaseUrl is { } apiUrl &&
            Security.EndpointValidator.ValidateAndNormalize(ProviderKind.OpenAiCompatible, apiUrl, false).Scheme != Uri.UriSchemeHttps)
            throw I18nCatalog.Error("settings.invalid");
        if (settings.OAuthEnabled && (settings.OAuthProfile is null || settings.OAuthApiBaseUrl is null))
            throw I18nCatalog.Error("settings.invalid");
    }
}
