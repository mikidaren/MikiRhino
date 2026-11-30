using MikiRhino.Core.Configuration;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Providers.Providers;

public sealed class MagpieGatewayPreset(HttpClient? httpClient = null) : IModelProvider, IDisposable
{
    private readonly OpenAiCompatibleProvider provider = new(ProviderKind.MagpieGateway, httpClient);
    public ProviderKind Kind => ProviderKind.MagpieGateway;
    public Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey, CancellationToken cancellationToken = default)
        => provider.ListModelsAsync(config, apiKey, cancellationToken);
    public IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey, ChatCompletionRequest request, CancellationToken cancellationToken = default)
        => provider.StreamCompletionAsync(config, apiKey, request, cancellationToken);
    public void Dispose() => provider.Dispose();
}
