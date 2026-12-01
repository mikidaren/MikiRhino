using MikiRhino.Core.Configuration;

namespace MikiRhino.Providers.Contracts;

/// <summary>Null tool support means the provider has not declared that capability.</summary>
public sealed record ModelDescriptor(
    string Id,
    string DisplayName,
    bool? SupportsTools,
    ProviderKind ProviderKind,
    string? Group = null,
    string? MagpieLabel = null);
