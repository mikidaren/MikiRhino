namespace MikiRhino.Core.Security;

public interface ISecretStore
{
    Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default);
    Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default);
    Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default);
}
