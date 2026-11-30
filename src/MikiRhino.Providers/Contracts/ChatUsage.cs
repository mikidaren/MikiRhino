namespace MikiRhino.Providers.Contracts;

/// <summary>Provider-reported counters. Null means unreported; snapshots are not additive.</summary>
public sealed record ChatUsage(
    long? InputTokens = null,
    long? OutputTokens = null,
    long? CachedInputTokens = null,
    long? CacheWriteTokens = null);
