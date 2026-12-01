using System.Diagnostics;
using System.Text;
using MikiRhino.Tools.Ifc.Localization;
using MikiRhino.Tools.Ifc.Models;

namespace MikiRhino.Tools.Ifc.Engines;

public static class IfcWorkerRunner
{
    public static async Task<IfcReadbackResult> RunAsync(IfcExportPlan plan, CancellationToken cancellationToken = default, TimeSpan? timeout = null)
    {
        var runtime = IfcProvenanceValidator.Validate(plan.RuntimeRoot);
        if (!runtime.Validated || runtime.ManifestSha256 != plan.ManifestSha256 || runtime.PythonExePath != plan.PythonExePath)
            throw IfcI18n.Error("ifc.runtimeInvalid");
        var start = new ProcessStartInfo(plan.PythonExePath) { UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = plan.RuntimeRoot, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in plan.PythonArguments) start.ArgumentList.Add(argument);
        start.Environment.Clear();
        foreach (var key in new[] { "SystemRoot", "WINDIR", "TEMP", "TMP" })
            if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
        using var process = new Process { StartInfo = start };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout ?? TimeSpan.FromMinutes(2));
        cancellationToken.ThrowIfCancellationRequested();
        if (!process.Start()) throw IfcI18n.Error("ifc.workerFailed");
        try
        {
            var stdout = ReadBoundedAsync(process.StandardOutput, 512 * 1024, deadline.Token);
            var stderr = ReadBoundedAsync(process.StandardError, 8192, deadline.Token);
            var exit = process.WaitForExitAsync(deadline.Token);
            await Task.WhenAll(stdout, stderr, exit).ConfigureAwait(false);
            if (process.ExitCode != 0) throw IfcI18n.Error("ifc.workerFailed");
            var result = IfcReadbackParser.Parse(await stdout.ConfigureAwait(false));
            if (!result.Success) throw IfcI18n.Error(result.Errors[0]);
            if (!string.Equals(result.ProjectSha256, IfcExportGuard.HashFile(plan.ProjectJsonPath), StringComparison.OrdinalIgnoreCase))
                throw IfcI18n.Error("ifc.readbackInvalid");
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw IfcI18n.Error("ifc.workerTimeout"); }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task<string> ReadBoundedAsync(StreamReader input, int limit, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        var buffer = new char[2048];
        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                if (text.Length > limit) throw IfcI18n.Error("ifc.workerFailed");
                return text.ToString();
            }
            // Drain both pipes through EOF even after overflow so the child can exit.
            if (text.Length <= limit) text.Append(buffer, 0, Math.Min(read, limit + 1 - text.Length));
        }
    }
}
