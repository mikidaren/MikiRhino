using System.Collections.Concurrent;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Security;

public sealed class InMemorySecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> secrets = new(StringComparer.Ordinal);

    public Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        Validate(profileKey, cancellationToken);
        return Task.FromResult(secrets.TryGetValue(profileKey, out var secret) ? secret : null);
    }

    public Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default)
    {
        Validate(profileKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(secret)) throw I18nCatalog.Error("secret.invalidValue");
        secrets[profileKey] = secret;
        return Task.CompletedTask;
    }

    public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        Validate(profileKey, cancellationToken);
        secrets.TryRemove(profileKey, out _);
        return Task.CompletedTask;
    }

    private static void Validate(string profileKey, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(profileKey) || profileKey.Any(char.IsControl))
            throw I18nCatalog.Error("secret.invalidProfile");
    }
}
