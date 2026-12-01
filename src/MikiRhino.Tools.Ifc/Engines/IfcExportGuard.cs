using System.Security.Cryptography;
using MikiRhino.Tools.Ifc.Localization;
using MikiRhino.Tools.Ifc.Models;

namespace MikiRhino.Tools.Ifc.Engines;

public static class IfcExportGuard
{
    public static IfcExportPlan CreatePlan(IfcRuntimeStatus runtime, string outputPath, string projectJsonPath, string workerPath, bool overwrite = false)
    {
        if (!runtime.Validated || runtime.RuntimeRoot is null || runtime.PythonExePath is null || runtime.ManifestSha256 is null)
            throw IfcI18n.Error("ifc.runtimeInvalid");
        var destination = ValidatePath(outputPath);
        var existing = HashFile(destination);
        if (existing is not null && !overwrite) throw IfcI18n.Error("ifc.overwriteDenied");
        if (!Path.IsPathFullyQualified(projectJsonPath) || !File.Exists(projectJsonPath) || !Path.IsPathFullyQualified(workerPath) || !File.Exists(workerPath))
            throw IfcI18n.Error("ifc.invalidPath");
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".miki-{Guid.NewGuid():N}.ifc");
        return new(destination, projectJsonPath, Array.AsReadOnly(new[] { "-I", "-S", "-B", workerPath,
            "--runtime", runtime.RuntimeRoot, "--project", projectJsonPath, "--output", temporary }),
            runtime.PythonExePath, temporary, runtime.RuntimeRoot, runtime.ManifestSha256, existing);
    }

    public static string ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 4096 || path != path.Trim() || !Path.IsPathFullyQualified(path) ||
            path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.Any(char.IsControl) ||
            path.Split('/', '\\').Any(part => part is "." or "..")) throw IfcI18n.Error("ifc.invalidPath");
        var full = Path.GetFullPath(path);
        var name = Path.GetFileName(full);
        var stem = name.Split('.')[0];
        if (!string.Equals(Path.GetExtension(full), ".ifc", StringComparison.OrdinalIgnoreCase) || name.Length <= 4 ||
            name.Any(c => "<>:\"|?*\\".Contains(c)) || name.EndsWith(' ') ||
            new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem, StringComparer.OrdinalIgnoreCase) ||
            !Directory.Exists(Path.GetDirectoryName(full)) || Directory.Exists(full)) throw IfcI18n.Error("ifc.invalidPath");
        try { IfcProvenanceValidator.RejectLinks(full); }
        catch (IOException) { throw IfcI18n.Error("ifc.invalidPath"); }
        return full;
    }

    public static IfcArtifact Publish(IfcExportPlan plan, string verifiedSha256, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidatePath(plan.OutputIfcPath);
        ValidatePath(plan.TemporaryIfcPath);
        using (var input = new FileStream(plan.TemporaryIfcPath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Span<byte> header = stackalloc byte[13];
            if (input.Length <= 100 || input.Read(header) != 13 || !header.SequenceEqual("ISO-10303-21;"u8))
                throw IfcI18n.Error("ifc.readbackInvalid");
        }
        var produced = HashFile(plan.TemporaryIfcPath)!;
        if (!string.Equals(produced, verifiedSha256, StringComparison.OrdinalIgnoreCase)) throw IfcI18n.Error("ifc.readbackInvalid");
        if (HashFile(plan.OutputIfcPath) != plan.ExistingSha256) throw IfcI18n.Error("ifc.targetChanged");
        string? backup = null;
        var published = false;
        try
        {
            if (plan.ExistingSha256 is not null)
            {
                backup = Path.Combine(Path.GetDirectoryName(plan.OutputIfcPath)!, $".miki-{Guid.NewGuid():N}.recovery.ifc");
                File.Move(plan.OutputIfcPath, backup, false);
                if (HashFile(backup) != plan.ExistingSha256) throw IfcI18n.Error("ifc.targetChanged");
            }
            cancellationToken.ThrowIfCancellationRequested();
            ValidatePath(plan.OutputIfcPath);
            File.Move(plan.TemporaryIfcPath, plan.OutputIfcPath, false);
            published = true;
            if (HashFile(plan.OutputIfcPath) != produced) throw IfcI18n.Error("ifc.targetChanged");
            if (backup is not null) File.Delete(backup);
            return new(plan.OutputIfcPath, new FileInfo(plan.OutputIfcPath).Length, produced);
        }
        catch (Exception exception)
        {
            if (!published && backup is not null && !File.Exists(plan.OutputIfcPath) && !Directory.Exists(plan.OutputIfcPath))
            {
                try { File.Move(backup, plan.OutputIfcPath, false); backup = null; }
                catch (Exception recovery) when (recovery is IOException or UnauthorizedAccessException) { /* Retained and reported below. */ }
            }
            exception.Data["filePublished"] = published;
            exception.Data["recoveryPath"] = backup;
            throw;
        }
    }

    public static string? HashFile(string path)
    {
        if (!File.Exists(path)) return null;
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Convert.ToHexString(SHA256.HashData(input));
    }
}
