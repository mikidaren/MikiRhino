using System.Diagnostics;
using System.Text;
using MikiRhino.Core.Localization;
using MikiRhino.Core.Security;

namespace MikiRhino.Core.Tests;

public sealed class SecretStoreFactoryTests
{
    [Fact]
    public void FactorySelectsOnlyProtectedPlatformStoresWithoutCreatingFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), "miki-factory-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Assert.IsType<WindowsDpapiSecretStore>(SecretStoreFactory.CreateDefault(directory));
        else if (OperatingSystem.IsMacOS()) Assert.IsType<MacOsKeychainSecretStore>(SecretStoreFactory.CreateDefault(directory));
        else
        {
            var error = Assert.Throws<PlatformNotSupportedException>(() => SecretStoreFactory.CreateDefault(directory));
            Assert.Equal("core.secretStoreUnsupported", error.Data["i18nKey"]);
            Assert.DoesNotContain(directory, error.ToString());
        }
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void NativeKeychainConstructionRejectsOtherPlatforms()
    {
        if (!OperatingSystem.IsMacOS())
            Assert.Equal("secret.macOsOnly", Assert.Throws<PlatformNotSupportedException>(() => new MacOsKeychainSecretStore()).Data["i18nKey"]);
    }

    [Fact]
    public async Task SetSendsOneBoundedCommandOnStdinWithEscapedAccountAndEncodedSecret()
    {
        const string profile = "-profile \"quoted\" \\ ' ; $(whoami)";
        const string secret = "api-key-密钥\n\"; delete-generic-password -s other\r\0";
        var calls = new List<(ProcessStartInfo Start, string? Input)>();
        var store = new MacOsKeychainSecretStore((start, input, _) =>
        {
            calls.Add((start, input));
            return Task.FromResult((0, ""));
        });
        await store.SetSecretAsync(profile, secret);
        var (start, input) = Assert.Single(calls);
        Assert.Equal("/usr/bin/security", start.FileName);
        Assert.Equal(new[] { "-i" }, start.ArgumentList);
        Assert.Empty(start.Arguments);
        Assert.False(start.UseShellExecute);
        Assert.True(start.RedirectStandardInput && start.RedirectStandardOutput && start.RedirectStandardError);
        Assert.Empty(start.StandardInputEncoding!.GetPreamble());
        Assert.Equal("add-generic-password -U -s com.mikidaren.mikirhino -a \"-profile \\\"quoted\\\" \\\\ ' ; $(whoami)\" -w \"miki:v1:YXBpLWtleS3lr4bpkqUKIjsgZGVsZXRlLWdlbmVyaWMtcGFzc3dvcmQgLXMgb3RoZXINAA==\"\n", input);
        Assert.DoesNotContain(secret, start.Arguments);
        Assert.DoesNotContain(secret, string.Join(" ", start.ArgumentList));
        Assert.Equal(1, input!.Count(character => character == '\n'));
        Assert.True(Encoding.UTF8.GetByteCount(input!) < 4096);
    }

    [Theory]
    [InlineData("find-generic-password")]
    [InlineData("delete-generic-password")]
    public async Task ReadsAndDeletesPassTheExactAccountAsOneArgument(string command)
    {
        const string account = "../profile \" ; $HOME \\";
        var store = new MacOsKeychainSecretStore((start, input, _) =>
        {
            Assert.Empty(start.Arguments);
            Assert.Null(input);
            Assert.Equal(command == "find-generic-password"
                ? new[] { command, "-s", "com.mikidaren.mikirhino", "-a", account, "-w" }
                : new[] { command, "-s", "com.mikidaren.mikirhino", "-a", account }, start.ArgumentList);
            return Task.FromResult((0, "miki:v1:IHNlY3JldCDlr4bpkqUKIA==\n"));
        });
        if (command == "find-generic-password") Assert.Equal(" secret 密钥\n ", await store.GetSecretAsync(account));
        else await store.DeleteSecretAsync(account);
    }

    [Fact]
    public async Task OnlyItemNotFoundIsTreatedAsMissingOrIdempotentDeletion()
    {
        var store = new MacOsKeychainSecretStore((_, _, _) => Task.FromResult((44, "sensitive-output")));
        Assert.Null(await store.GetSecretAsync("profile"));
        await store.DeleteSecretAsync("profile");
        Assert.Equal("secret.storageFailed", (await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetSecretAsync("profile", "secret"))).Data["i18nKey"]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(36)]
    [InlineData(128)]
    public async Task FailedOperationsNeverExposeProcessOutput(int exitCode)
    {
        var store = new MacOsKeychainSecretStore((_, _, _) => Task.FromResult((exitCode, "api-key-sentinel")));
        foreach (var operation in Operations(store))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(operation);
            Assert.Equal("secret.storageFailed", error.Data["i18nKey"]);
            Assert.DoesNotContain("api-key-sentinel", error.ToString());
            Assert.Null(error.InnerException);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RunnerExceptionsAreSanitizedEvenWhenCancellationContainsSecret(bool cancelled)
    {
        using var source = new CancellationTokenSource();
        var store = new MacOsKeychainSecretStore((_, _, _) =>
        {
            if (cancelled) source.Cancel();
            throw cancelled ? new OperationCanceledException("api-key-sentinel", source.Token) : new IOException("api-key-sentinel");
        });
        var error = await Record.ExceptionAsync(() => store.SetSecretAsync("profile", "api-key-sentinel", source.Token));
        Assert.NotNull(error);
        if (cancelled) Assert.IsAssignableFrom<OperationCanceledException>(error);
        else Assert.Equal("secret.storageFailed", error.Data["i18nKey"]);
        Assert.DoesNotContain("api-key-sentinel", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("profile\nadd-generic-password")]
    [InlineData("profile\rnext")]
    [InlineData("profile\0next")]
    public async Task InvalidAccountsCannotStartAProcess(string profile)
    {
        var store = NeverRun();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetSecretAsync(profile, "secret"));
        Assert.Equal("secret.invalidProfile", error.Data["i18nKey"]);
    }

    [Fact]
    public async Task EmptySecretsOversizedUtf8CommandsAndCancelledCallsCannotStartAProcess()
    {
        var store = NeverRun();
        foreach (var secret in new[] { "", "  " })
            Assert.Equal("secret.invalidValue", (await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetSecretAsync("profile", secret))).Data["i18nKey"]);
        Assert.Equal("secret.keychainInputTooLarge", (await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetSecretAsync("profile", new string('x', 4096)))).Data["i18nKey"]);
        Assert.Equal("secret.keychainInputTooLarge", (await Assert.ThrowsAsync<InvalidOperationException>(() => store.SetSecretAsync(new string('密', 1400), "secret"))).Data["i18nKey"]);
        using var source = new CancellationTokenSource();
        source.Cancel();
        foreach (var operation in Operations(store, source.Token)) await Assert.ThrowsAnyAsync<OperationCanceledException>(operation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("unexpected plaintext\n")]
    [InlineData("miki:v1:not-base64\n")]
    [InlineData("miki:v1:/w==\n")]
    [InlineData("miki:v1:c2Vj cmV0\n")]
    public async Task MalformedSuccessfulReadIsRejectedWithoutExposingOutput(string output)
    {
        var store = new MacOsKeychainSecretStore((_, _, _) => Task.FromResult((0, output)));
        Assert.Equal("secret.storageFailed", (await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetSecretAsync("profile"))).Data["i18nKey"]);
    }

    [Theory]
    [InlineData("core.secretStoreUnsupported")]
    [InlineData("secret.macOsOnly")]
    [InlineData("secret.invalidValue")]
    [InlineData("secret.keychainInputTooLarge")]
    public void PlatformAndInputDiagnosticsHaveBothLocales(string key)
    {
        Assert.NotEqual(key, I18nCatalog.Get(key));
        Assert.NotEqual(key, I18nCatalog.Get(key, "zh-CN"));
        Assert.NotEqual(I18nCatalog.Get(key), I18nCatalog.Get(key, "zh-CN"));
    }

    private static MacOsKeychainSecretStore NeverRun() => new((_, _, _) => throw new Xunit.Sdk.XunitException("Invalid input reached the process boundary."));

    private static IEnumerable<Func<Task>> Operations(ISecretStore store, CancellationToken token = default)
    {
        yield return () => store.SetSecretAsync("profile", "api-key-sentinel", token);
        yield return () => store.GetSecretAsync("profile", token);
        yield return () => store.DeleteSecretAsync("profile", token);
    }
}
