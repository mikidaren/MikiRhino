using MikiRhino.Benchmarks;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, signal) => { signal.Cancel = true; cancellation.Cancel(); };
return await BenchmarkCli.RunAsync(args, Console.Out, Console.Error, cancellation.Token);
