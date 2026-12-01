using MikiRhino.Core.Configuration;

namespace MikiRhino.Benchmarks;

internal static class BenchmarkCli
{
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken)
    {
        try
        {
            if (args is ["--help"])
            {
                await output.WriteLineAsync(BenchmarkText.Get("cli.usage"));
                return 0;
            }
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < args.Length; i++)
            {
                var name = args[i];
                if (name is "--live" or "--offline")
                {
                    if (!values.TryAdd(name, "")) throw Error("cli.usage");
                    continue;
                }
                if (name is not ("--provider" or "--base-url" or "--model" or "--api-key-env" or "--out" or "--case") ||
                    i + 1 == args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal) ||
                    !values.TryAdd(name, args[++i])) throw Error("cli.usage");
            }
            var live = values.ContainsKey("--live");
            string[] liveOptions = ["--provider", "--base-url", "--model", "--api-key-env"];
            if (live && (values.ContainsKey("--offline") || liveOptions.Any(option => !values.ContainsKey(option))) ||
                !live && liveOptions.Any(values.ContainsKey)) throw Error("cli.usage");
            var cases = BenchmarkRunner.SelectCases(values.GetValueOrDefault("--case"));
            Scorecard card;
            if (live)
            {
                var provider = values["--provider"];
                if (!Enum.GetNames<ProviderKind>().Contains(provider, StringComparer.OrdinalIgnoreCase)) throw Error("cli.provider");
                var model = values["--model"];
                if (model.Any(char.IsControl)) throw Error("cli.model");
                var environmentName = values["--api-key-env"];
                if (environmentName.Contains('=') || environmentName.Any(char.IsControl)) throw Error("cli.environment");
                ProviderEndpointConfig endpoint;
                try { endpoint = new(Enum.Parse<ProviderKind>(provider, true), values["--base-url"], model,
                    profileId: "benchmark-live", allowMissingKeyForLoopback: true); }
                catch (InvalidOperationException) { throw Error("cli.endpoint"); }
                card = await BenchmarkRunner.RunLiveAsync(endpoint, environmentName, cases, cancellationToken);
            }
            else card = await BenchmarkRunner.RunOfflineAsync(cases, cancellationToken);
            ScorecardWriter.Write(card, values.GetValueOrDefault("--out") ?? Path.Combine("artifacts", "benchmarks"));
            // Paths, argument values and exception text can contain credentials: never echo them.
            await output.WriteLineAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                BenchmarkText.Get("cli.result"), card.Mode, card.Passed, card.TotalCases));
            return card.Passed == card.TotalCases ? 0 : 1;
        }
        catch (CliException failure) { await error.WriteLineAsync(BenchmarkText.Get(failure.Key)); return 2; }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { await error.WriteLineAsync(BenchmarkText.Get("cli.cancelled")); return 130; }
        catch (Exception)
        { await error.WriteLineAsync(BenchmarkText.Get("cli.failed")); return 2; }
    }

    internal static Exception Error(string key) => new CliException(key);
    private sealed class CliException(string key) : Exception { public string Key { get; } = key; }
}
