using System.Text;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Providers.Auth;

namespace MikiRhino.Providers.Tests;

public sealed class OAuthDpapiIntegrationTests
{
    [Fact]
    public async Task OAuthEnvelopeUsesRealWindowsProtectionOrFailsClosedWithoutPlaintextFallback()
    {
        var directory = Path.Combine(Path.GetTempPath(), "miki-oauth-dpapi-" + Guid.NewGuid().ToString("N"));
        const string access = "native-access-sentinel-93817";
        const string refresh = "native-refresh-sentinel-48362";
        var profile = new OAuthProviderProfile("openai", "https://id.example/authorize", "https://id.example/token", "registered-client");
        var tokens = new OAuthTokens(access, refresh, DateTimeOffset.UtcNow.AddHours(1), null, profile.Issuer, OAuthProfileBinding.Fingerprint(profile));
        try
        {
            using var store = new OAuthTokenStore(new WindowsDpapiSecretStore(directory));
            if (!OperatingSystem.IsWindows())
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("endpoint", profile, "https://api.example/v1", tokens));
                Assert.Equal("auth.storageFailed", error.Data["i18nKey"]);
                Assert.DoesNotContain(access, error.ToString()); Assert.DoesNotContain(refresh, error.ToString());
                Assert.False(Directory.Exists(directory));
                return;
            }
            await store.SaveAsync("endpoint", profile, "https://api.example/v1", tokens);
            var encrypted = await File.ReadAllBytesAsync(Assert.Single(Directory.GetFiles(directory)));
            Assert.DoesNotContain(access, Encoding.UTF8.GetString(encrypted));
            Assert.DoesNotContain(refresh, Encoding.UTF8.GetString(encrypted));
            using var reopened = new OAuthTokenStore(new WindowsDpapiSecretStore(directory));
            Assert.Equal(access, await reopened.GetValidAccessTokenAsync("endpoint", profile, "https://api.example/v1"));
            await reopened.ClearAsync("endpoint");
            Assert.False((await store.GetStatusAsync("endpoint", profile, "https://api.example/v1")).IsLoggedIn);
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
