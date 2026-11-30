using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Contracts;
using MikiRhino.Providers.Providers;

namespace MikiRhino.Providers;

public sealed class ModelProviderRouter : IDisposable
{
    private readonly ISecretStore _secretStore;
    private readonly IReadOnlyDictionary<ProviderKind, IModelProvider> _providers;
    private readonly bool _ownsProviders;
    private bool _disposed;

    public ModelProviderRouter(ISecretStore secretStore, IEnumerable<IModelProvider>? providers = null)
    {
        ArgumentNullException.ThrowIfNull(secretStore);
        _secretStore = secretStore;
        _ownsProviders = providers is null;
        _providers = (providers ?? [new OpenAiCompatibleProvider(), new AnthropicMessagesProvider(),
            new GeminiProvider(), new MagpieGatewayPreset()]).ToDictionary(provider => provider.Kind);
    }

    public IModelProvider GetProvider(ProviderKind kind)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _providers.TryGetValue(kind, out var provider) ? provider : throw I18nCatalog.Error("provider.unsupported");
    }

    public static string GetEndpointFingerprint(ProviderEndpointConfig config)
    {
        var uri = config.BaseUri;
        var path = uri.AbsolutePath.TrimEnd('/');
        if (path.Length == 0) path = config.Kind == ProviderKind.Gemini ? "/v1beta" : "/v1";
        var normalized = new UriBuilder(uri) { Host = uri.IdnHost, Port = uri.IsDefaultPort ? -1 : uri.Port, Path = path }.Uri.AbsoluteUri;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(config.Kind + "\n" + normalized)));
    }

    public bool RequiresEndpointSwitchConfirmation(string? previousFingerprint, ProviderEndpointConfig nextConfig) =>
        !string.IsNullOrEmpty(previousFingerprint) && !string.Equals(previousFingerprint, GetEndpointFingerprint(nextConfig), StringComparison.Ordinal);

    public async Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(
        ProviderEndpointConfig config, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var provider = GetProvider(config.Kind);
        var key = await _secretStore.GetSecretAsync(config.ProfileId, cancellationToken).ConfigureAwait(false);
        return await provider.ListModelsAsync(config, key, cancellationToken).ConfigureAwait(false);
    }

    public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(
        ProviderEndpointConfig config, ChatCompletionRequest request, string? previousFingerprint = null,
        bool endpointSwitchConfirmed = false, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Messages.Count > 0 && !endpointSwitchConfirmed && RequiresEndpointSwitchConfirmation(previousFingerprint, config))
            throw I18nCatalog.Error("provider.endpointSwitch");
        var provider = GetProvider(config.Kind);
        var key = await _secretStore.GetSecretAsync(config.ProfileId, cancellationToken).ConfigureAwait(false);
        await foreach (var delta in provider.StreamCompletionAsync(config, key, request, cancellationToken).ConfigureAwait(false))
            yield return delta;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsProviders)
            foreach (var provider in _providers.Values.OfType<IDisposable>()) provider.Dispose();
    }
}
