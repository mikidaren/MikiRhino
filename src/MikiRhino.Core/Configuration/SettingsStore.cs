using System.Text.Json;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Configuration;

public sealed class SettingsStore
{
    private readonly string path;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public SettingsStore(string path)
    {
        try { this.path = Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException)
        { throw I18nCatalog.Error("settings.invalid"); }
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
        settings.OAuthProfile?.Validate();
        if (settings.OAuthApiBaseUrl is { } apiUrl &&
            Security.EndpointValidator.ValidateAndNormalize(ProviderKind.OpenAiCompatible, apiUrl, false).Scheme != Uri.UriSchemeHttps)
            throw I18nCatalog.Error("settings.invalid");
        if (settings.OAuthEnabled && (settings.OAuthProfile is null || settings.OAuthApiBaseUrl is null))
            throw I18nCatalog.Error("settings.invalid");
    }
}
