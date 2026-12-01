using System.Text;
using MikiRhino.Core.Security;

namespace MikiRhino.Core.Tests;

public sealed class SecretStoreTests
{
    [Fact]
    public async Task InMemorySupportsConcurrentProfilesAndSetGetDelete()
    {
        var store = new InMemorySecretStore();
        Assert.Null(await store.GetSecretAsync("missing"));
        await Task.WhenAll(Enumerable.Range(0, 64).Select(index => Task.Run(async () =>
        {
            var profile = "profile-" + index;
            await store.SetSecretAsync(profile, "secret-" + index);
            Assert.Equal("secret-" + index, await store.GetSecretAsync(profile));
            await store.SetSecretAsync(profile, "replacement");
            Assert.Equal("replacement", await store.GetSecretAsync(profile));
            await store.DeleteSecretAsync(profile);
            Assert.Null(await store.GetSecretAsync(profile));
        })));
        await store.DeleteSecretAsync("missing");
    }

    [Fact]
    public async Task InMemoryCancellationDoesNotChangeExistingSecret()
    {
        var store = new InMemorySecretStore();
        await store.SetSecretAsync("profile", "original");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SetSecretAsync("profile", "replacement", cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DeleteSecretAsync("profile", cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.GetSecretAsync("profile", cancellation.Token));
        Assert.Equal("original", await store.GetSecretAsync("profile"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("bad\nprofile")]
    public async Task InMemoryRejectsInvalidProfilesWithLocalizedError(string profile)
    {
        var store = new InMemorySecretStore();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetSecretAsync(profile, "secret"));
        Assert.Equal("secret.invalidProfile", error.Data["i18nKey"]);
    }

    [Fact]
    public async Task DpapiProtectsAtRestAndDeletesOnWindowsOrExplicitlyRejectsOtherPlatforms()
    {
        var directory = Path.Combine(Path.GetTempPath(), "miki-secrets-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new WindowsDpapiSecretStore(directory);
            if (!OperatingSystem.IsWindows())
            {
                var error = await Assert.ThrowsAsync<PlatformNotSupportedException>(() => store.SetSecretAsync("profile", "secret"));
                Assert.Equal("secret.windowsOnly", error.Data["i18nKey"]);
                await Assert.ThrowsAsync<PlatformNotSupportedException>(() => store.GetSecretAsync("profile"));
                await Assert.ThrowsAsync<PlatformNotSupportedException>(() => store.DeleteSecretAsync("profile"));
                Assert.False(Directory.Exists(directory));
                return;
            }
            const string profile = "../private-profile";
            const string secret = "api-key-sentinel-密钥";
            await store.DeleteSecretAsync(profile);
            Assert.False(Directory.Exists(directory));
            Assert.Null(await store.GetSecretAsync(profile));
            await store.SetSecretAsync(profile, secret);
            var storedFile = Assert.Single(Directory.GetFiles(directory));
            Assert.Matches("^[A-F0-9]{64}\\.bin$", Path.GetFileName(storedFile));
            Assert.DoesNotContain("private-profile", storedFile);
            Assert.DoesNotContain("api-key-sentinel", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(storedFile)));
            Assert.Equal(secret, await new WindowsDpapiSecretStore(directory).GetSecretAsync(profile));
            await store.SetSecretAsync(profile, "updated");
            Assert.Equal("updated", await store.GetSecretAsync(profile));
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SetSecretAsync(profile, "cancelled", cancellation.Token));
            Assert.Equal("updated", await store.GetSecretAsync(profile));
            await File.WriteAllBytesAsync(storedFile, [1, 2, 3]);
            var corrupt = await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetSecretAsync(profile));
            Assert.Equal("secret.storageFailed", corrupt.Data["i18nKey"]);
            await store.DeleteSecretAsync(profile);
            Assert.Null(await store.GetSecretAsync(profile));
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
