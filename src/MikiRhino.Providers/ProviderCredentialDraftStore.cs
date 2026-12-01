using MikiRhino.Core.Configuration;

namespace MikiRhino.Providers;

/// <summary>Short-lived, native-only key staging between Test and Save; never persisted by testing.</summary>
public sealed class ProviderCredentialDraftStore(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private Draft? pending;

    public void Stage(ProviderEndpointConfig endpoint, string key) =>
        Interlocked.Exchange(ref pending, new Draft(ModelProviderRouter.GetEndpointFingerprint(endpoint), key, clock.GetUtcNow().AddMinutes(5)));

    public string? Peek(ProviderEndpointConfig endpoint)
    {
        var draft = Volatile.Read(ref pending);
        return draft is not null && clock.GetUtcNow() < draft.Expires &&
            draft.Fingerprint == ModelProviderRouter.GetEndpointFingerprint(endpoint) ? draft.Key : null;
    }

    public Func<ProviderEndpointConfig, string?> Take()
    {
        var draft = Interlocked.Exchange(ref pending, null);
        return endpoint => draft is not null && clock.GetUtcNow() < draft.Expires &&
            draft.Fingerprint == ModelProviderRouter.GetEndpointFingerprint(endpoint) ? draft.Key : null;
    }

    public void Clear() => Interlocked.Exchange(ref pending, null);
    private sealed class Draft(string fingerprint, string key, DateTimeOffset expires)
    {
        public string Fingerprint { get; } = fingerprint;
        public string Key { get; } = key;
        public DateTimeOffset Expires { get; } = expires;
        public override string ToString() => "Credential draft (protected)";
    }
    public override string ToString() => nameof(ProviderCredentialDraftStore);
}
