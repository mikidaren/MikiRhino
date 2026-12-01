using System.Security.Cryptography;
using MikiRhino.Tools.Drawing.Localization;

namespace MikiRhino.Tools.Drawing.Engines;

public sealed record PdfArtifact(string Path, long Length, string Sha256, string? RecoveryPath = null, bool CadUndoable = false);

/// <summary>Owns a validated destination snapshot. Publishing never unconditionally replaces a path after checking it.</summary>
public static class PdfOutputGuard
{
    public static PdfOutputTarget Prepare(string path, bool overwrite = false) => Prepare(path, overwrite, new PdfFileOperations());

    internal static PdfOutputTarget Prepare(string path, bool overwrite, PdfFileOperations files)
    {
        var fullPath = ValidatePath(path);
        var expected = Snapshot(fullPath);
        if (expected is not null && !overwrite) throw DrawingI18n.Error("drawing.overwriteDenied");
        return new(fullPath, expected, files);
    }

    internal static string ValidatePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 4096 || path != path.Trim() ||
            !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
            path.Split('/', '\\').Any(p => p is "." or "..") || path.Any(char.IsControl))
            throw DrawingI18n.Error("drawing.invalidPath");
        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        { throw DrawingI18n.Error("drawing.invalidPath"); }
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal) || fullPath.StartsWith("//", StringComparison.Ordinal))
            throw DrawingI18n.Error("drawing.invalidPath");
        var name = Path.GetFileName(fullPath);
        var stem = name.Split('.')[0];
        if (!string.Equals(Path.GetExtension(fullPath), ".pdf", StringComparison.OrdinalIgnoreCase) ||
            name.Length <= 4 || name.Any(c => "<>:\"|?*\\".Contains(c)) || name.EndsWith(' ') ||
            new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(stem, StringComparer.OrdinalIgnoreCase))
            throw DrawingI18n.Error("drawing.invalidPath");
        var directory = new DirectoryInfo(Path.GetDirectoryName(fullPath)!);
        if (!directory.Exists) throw DrawingI18n.Error("drawing.invalidPath");
        for (var parent = directory; parent is not null; parent = parent.Parent)
            if (parent.LinkTarget is not null || (parent.Attributes & FileAttributes.ReparsePoint) != 0)
                throw DrawingI18n.Error("drawing.invalidPath");
        if (Directory.Exists(fullPath) || new FileInfo(fullPath).LinkTarget is not null ||
            (File.Exists(fullPath) && (File.GetAttributes(fullPath) & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0))
            throw DrawingI18n.Error("drawing.invalidPath");
        return fullPath;
    }

    internal sealed record Fingerprint(long Length, string Sha256);
    internal static Fingerprint? Snapshot(string path)
    {
        if (!File.Exists(path)) return null;
        // Refuse concurrent writers while obtaining a fingerprint; recheck after taking ownership by rename.
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return new(input.Length, Convert.ToHexString(SHA256.HashData(input)));
    }

    internal static bool EntryExists(string path) => File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null;
}

public sealed class PdfOutputTarget
{
    private readonly PdfOutputGuard.Fingerprint? _expected;
    private readonly PdfFileOperations _files;
    private int _used;
    public string Path { get; }
    internal PdfOutputTarget(string path, PdfOutputGuard.Fingerprint? expected, PdfFileOperations files)
    { Path = path; _expected = expected; _files = files; }

    /// <summary>
    /// Writes a private same-directory file and publishes it with an atomic no-replace rename.
    /// An approved existing file is first moved to recovery and verified. The overall overwrite has a brief gap;
    /// any competing destination is preserved. Filesystem effects cannot be rolled back by CAD Undo.
    /// </summary>
    public PdfArtifact Publish(Action<Stream> writePdf, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _used, 1) != 0) throw DrawingI18n.Error("drawing.targetChanged");
        var directory = System.IO.Path.GetDirectoryName(Path)!;
        var temporary = System.IO.Path.Combine(directory, $".miki-{Guid.NewGuid():N}.tmp");
        string? recovery = null;
        var published = false;
        var ownsTemporary = false;
        var ownsRecovery = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            PdfOutputGuard.ValidatePath(Path);
            PdfOutputGuard.Fingerprint produced;
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                ownsTemporary = true;
                writePdf(output);
                cancellationToken.ThrowIfCancellationRequested();
                output.Flush(flushToDisk: true);
                output.Position = 0;
                Span<byte> header = stackalloc byte[5];
                if (output.Length <= 5 || output.Read(header) != 5 || !header.SequenceEqual("%PDF-"u8))
                    throw DrawingI18n.Error("drawing.pdfEmpty");
                output.Position = 0;
                produced = new(output.Length, Convert.ToHexString(SHA256.HashData(output)));
            }
            PdfOutputGuard.ValidatePath(Path);
            if (PdfOutputGuard.Snapshot(Path) != _expected) throw DrawingI18n.Error("drawing.targetChanged");
            if (_expected is not null)
            {
                recovery = System.IO.Path.Combine(directory, $".miki-{Guid.NewGuid():N}.recovery.pdf");
                _files.Move(Path, recovery);
                ownsRecovery = true;
                // A writer or replacement between the previous check and rename must not be discarded.
                if (PdfOutputGuard.Snapshot(recovery) != _expected) throw DrawingI18n.Error("drawing.targetChanged");
            }
            PdfOutputGuard.ValidatePath(Path);
            cancellationToken.ThrowIfCancellationRequested();
            // Even overwrite=true never grants permission to clobber a new/racing destination.
            _files.Move(temporary, Path);
            ownsTemporary = false;
            published = true;
            if (PdfOutputGuard.Snapshot(Path) != produced) throw DrawingI18n.Error("drawing.targetChanged");
            if (recovery is not null && TryDelete(recovery)) recovery = null;
            return new(Path, produced.Length, produced.Sha256, recovery);
        }
        catch (Exception primary)
        {
            if (!published && ownsRecovery && recovery is not null && !PdfOutputGuard.EntryExists(Path))
            {
                try { _files.Move(recovery, Path); recovery = null; }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* Report retained recovery below. */ }
            }
            var cleaned = !ownsTemporary || TryDelete(temporary);
            if (primary is OperationCanceledException && (!ownsRecovery || recovery is null) && !published && cleaned) throw;
            var failure = primary.Data["i18nKey"] is string ? primary : DrawingI18n.Error("drawing.pdfFailed");
            failure.Data["filePublished"] = published;
            if (ownsRecovery && recovery is not null && PdfOutputGuard.EntryExists(recovery)) failure.Data["recoveryPath"] = recovery;
            if (!cleaned) failure.Data["temporaryPath"] = temporary;
            throw failure;
        }
    }

    private bool TryDelete(string path)
    {
        try { _files.Delete(path); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Filesystem publication boundary, replaceable by deterministic race/failure injection in portable tests.</summary>
internal class PdfFileOperations
{
    public virtual void Move(string source, string destination) => File.Move(source, destination, overwrite: false);
    public virtual void Delete(string path) => File.Delete(path);
}
