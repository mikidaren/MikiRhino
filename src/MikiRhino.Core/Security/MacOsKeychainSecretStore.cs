using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Security;

public sealed class MacOsKeychainSecretStore : ISecretStore
{
    private const string Service = "com.mikidaren.mikirhino";
    private const string ValuePrefix = "miki:v1:";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly Func<ProcessStartInfo, string?, CancellationToken, Task<(int ExitCode, string StandardOutput)>> runner;

    public MacOsKeychainSecretStore() : this(RunProcessAsync)
    {
        if (!OperatingSystem.IsMacOS()) throw SecretStoreFactory.Unsupported("secret.macOsOnly");
    }

    /// <summary>Supplies the process boundary, allowing contract tests without a native Keychain.</summary>
    public MacOsKeychainSecretStore(Func<ProcessStartInfo, string?, CancellationToken, Task<(int ExitCode, string StandardOutput)>> runner)
        => this.runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public async Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        Validate(profileKey, cancellationToken);
        var result = await ExecuteAsync(["find-generic-password", "-s", Service, "-a", profileKey, "-w"], null, cancellationToken);
        // errSecItemNotFound (-25300) becomes 44 in a Unix process exit status.
        if (result.ExitCode == 44) return null;
        if (result.ExitCode != 0) throw I18nCatalog.Error("secret.storageFailed");
        try
        {
            var value = result.StandardOutput.EndsWith('\n') ? result.StandardOutput[..^1] : result.StandardOutput;
            if (!value.StartsWith(ValuePrefix, StringComparison.Ordinal)) throw I18nCatalog.Error("secret.storageFailed");
            var encoded = value[ValuePrefix.Length..];
            var bytes = Convert.FromBase64String(encoded);
            try
            {
                if (Convert.ToBase64String(bytes) != encoded) throw I18nCatalog.Error("secret.storageFailed");
                var secret = Utf8.GetString(bytes);
                if (string.IsNullOrWhiteSpace(secret)) throw I18nCatalog.Error("secret.storageFailed");
                return secret;
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception error) when (error is FormatException or DecoderFallbackException)
        { throw I18nCatalog.Error("secret.storageFailed"); }
    }

    public async Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default)
    {
        Validate(profileKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(secret)) throw I18nCatalog.Error("secret.invalidValue");
        string encoded;
        try
        {
            var bytes = Utf8.GetBytes(secret);
            try { encoded = ValuePrefix + Convert.ToBase64String(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (EncoderFallbackException) { throw I18nCatalog.Error("secret.invalidValue"); }
        // security -i tokenizes lines itself (not through a shell). Base64 preserves non-ASCII
        // and control characters that `find-generic-password -w` would otherwise print as hex.
        var input = $"add-generic-password -U -s {Service} -a {Quote(profileKey)} -w {Quote(encoded)}\n";
        // Apple's interactive reader has a 4096-byte buffer, including the terminator.
        if (Utf8.GetByteCount(input) >= 4096) throw I18nCatalog.Error("secret.keychainInputTooLarge");
        var result = await ExecuteAsync(["-i"], input, cancellationToken);
        if (result.ExitCode != 0) throw I18nCatalog.Error("secret.storageFailed");
    }

    public async Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        Validate(profileKey, cancellationToken);
        var result = await ExecuteAsync(["delete-generic-password", "-s", Service, "-a", profileKey], null, cancellationToken);
        if (result.ExitCode is not (0 or 44)) throw I18nCatalog.Error("secret.storageFailed");
    }

    private async Task<(int ExitCode, string StandardOutput)> ExecuteAsync(string[] arguments, string? input, CancellationToken token)
    {
        var start = new ProcessStartInfo("/usr/bin/security")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Utf8, StandardOutputEncoding = Utf8
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            token.ThrowIfCancellationRequested();
            var result = await runner(start, input, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        { throw new OperationCanceledException(token); }
        // Never retain an inner exception or process output: either can contain credentials.
        catch (Exception) { throw I18nCatalog.Error("secret.storageFailed"); }
    }

    private static void Validate(string profileKey, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(profileKey) || profileKey.Any(char.IsControl))
            throw I18nCatalog.Error("secret.invalidProfile");
        try { _ = Utf8.GetByteCount(profileKey); }
        catch (EncoderFallbackException) { throw I18nCatalog.Error("secret.invalidProfile"); }
    }

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static async Task<(int ExitCode, string StandardOutput)> RunProcessAsync(ProcessStartInfo start, string? input, CancellationToken token)
    {
        using var process = new Process { StartInfo = start };
        if (!process.Start()) throw I18nCatalog.Error("secret.storageFailed");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        try
        {
            if (input is not null) await process.StandardInput.WriteAsync(input.AsMemory(), token).ConfigureAwait(false);
            process.StandardInput.Close(); // EOF preserves the single command's exit status.
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false));
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            await Task.WhenAll(output, errors).ConfigureAwait(false);
        }
    }
}
