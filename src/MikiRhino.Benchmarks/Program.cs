using MikiRhino.Benchmarks;

var directory = Path.Combine("artifacts", "benchmarks");
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--offline") continue;
    if (args[i] == "--out" && i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
        directory = args[++i];
    else
    {
        Console.Error.WriteLine("Usage / 用法: MikiRhino.Benchmarks [--offline] [--out DIR]");
        return 2;
    }
}
var card = await BenchmarkRunner.RunOfflineAsync();
ScorecardWriter.Write(card, directory);
var passed = card.Cases.Count(row => row.Passed);
Console.WriteLine($"{card.Mode}: {passed}/{card.Cases.Count} PASS · {Path.GetFullPath(directory)}");
return passed == card.Cases.Count ? 0 : 1;
