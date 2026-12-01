using MikiRhino.Core.Configuration;

namespace MikiRhino.Providers.Contracts;

public interface IModelProvider
{
    ProviderKind Kind { get; }

    Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(
        ProviderEndpointConfig config,
        string? apiKey,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(
        ProviderEndpointConfig config,
        string? apiKey,
        ChatCompletionRequest request,
        CancellationToken cancellationToken = default);
}
