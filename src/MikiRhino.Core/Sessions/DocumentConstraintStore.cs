using System.Text.Json;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Localization;

namespace MikiRhino.Core.Sessions;

public sealed record DocumentConstraints(IReadOnlyList<DesignConstraint> Rows, bool NeedsReplacement = false)
{
    internal string? UnreadableDocumentPath { get; init; }
    public IReadOnlyList<DesignConstraint> ForRun() => NeedsReplacement ? throw I18nCatalog.Error("constraints.unavailable") : Rows;
}

/// <summary>Bounded settings beside the conversation summary. Unsaved documents remain in panel memory.</summary>
public sealed class DocumentConstraintStore(string directory)
{
    private readonly string _directory = Path.GetFullPath(directory);
    private string FileFor(string documentPath)
    {
        var file = new FileInfo(Path.Combine(_directory, SessionHistoryStore.DocumentKey(documentPath) + ".constraints.json"));
        var directoryInfo = new DirectoryInfo(_directory);
        if (file.LinkTarget is not null || file.Exists && file.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
            directoryInfo.LinkTarget is not null || directoryInfo.Exists && directoryInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw I18nCatalog.Error("constraints.invalid");
        return file.FullName;
    }
    private static ReadOnlySpan<byte> RecoveryMarker => "{\"needsReplacement\":true}"u8;
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { MaxDepth = 3 };

    public DocumentConstraints Open(string documentPath, IReadOnlyList<string> secrets)
    {
        try { return new(Load(documentPath, secrets)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or System.Security.SecurityException)
        { return new([], NeedsReplacement: true) { UnreadableDocumentPath = documentPath }; }
    }

    /// <summary>Carry the runtime pin state to the document identity confirmed after a native save.</summary>
    public void PersistConfirmedSave(string documentPath, DocumentConstraints current)
    {
        if (!current.NeedsReplacement)
        {
            Save(documentPath, current.Rows, []);
            return;
        }

        // A same-document save preserves the original unreadable bytes. A new identity must
        // remember that the user still needs to replace the pins, even over an older pin list.
        if (current.UnreadableDocumentPath is { } original && Path.IsPathFullyQualified(original) &&
            SessionHistoryStore.DocumentKey(original) == SessionHistoryStore.DocumentKey(documentPath)) return;
        WriteAtomically(FileFor(documentPath), RecoveryMarker);
    }

    public DocumentConstraints Replace(string? documentPath, DocumentConstraints current, IReadOnlyList<DesignConstraint> rows,
        IReadOnlyList<string> secrets, bool replaceUnreadable)
    {
        if (current.NeedsReplacement != replaceUnreadable) throw I18nCatalog.Error("constraints.unavailable");
        var sanitized = DesignConstraint.Snapshot(rows, secrets);
        if (!string.IsNullOrWhiteSpace(documentPath)) Save(documentPath, sanitized, secrets);
        return new(sanitized);
    }

    public IReadOnlyList<DesignConstraint> Load(string documentPath, IReadOnlyList<string> secrets)
    {
        try
        {
            using var stream = new FileStream(FileFor(documentPath), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 64 * 1024) throw I18nCatalog.Error("constraints.invalid");
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            if (bytes.AsSpan().SequenceEqual(RecoveryMarker)) throw I18nCatalog.Error("constraints.unavailable");
            return DesignConstraint.Snapshot(JsonSerializer.Deserialize<DesignConstraint[]>(bytes, Options) ??
                throw I18nCatalog.Error("constraints.invalid"), secrets);
        }
        catch (FileNotFoundException) { return []; }
        catch (DirectoryNotFoundException) { return []; }
        catch (JsonException) { throw I18nCatalog.Error("constraints.invalid"); }
    }

    public void Save(string documentPath, IReadOnlyList<DesignConstraint> rows, IReadOnlyList<string> secrets)
    {
        var path = FileFor(documentPath);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(DesignConstraint.Snapshot(rows, secrets), Options);
        WriteAtomically(path, bytes);
    }

    private void WriteAtomically(string path, ReadOnlySpan<byte> bytes)
    {
        Directory.CreateDirectory(_directory);
        var temporary = Path.Combine(_directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
