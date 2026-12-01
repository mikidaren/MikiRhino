namespace MikiRhino.Core.Sessions;

/// <summary>Captures a native save destination, then confirms its document identity after the save callback.</summary>
public sealed record SessionSaveTarget
{
    public uint DocumentSerial { get; }
    public string DocumentPath { get; }
    private SessionSaveTarget(uint documentSerial, string documentPath) { DocumentSerial = documentSerial; DocumentPath = documentPath; }

    public static SessionSaveTarget? Capture(uint documentSerial, string? eventFileName, string? currentDocumentPath, bool exportSelected)
    {
        if (documentSerial == 0 || exportSelected) return null;
        // A supplied destination is authoritative. Invalid/export filenames must not fall back to another document.
        var path = NativePath(string.IsNullOrWhiteSpace(eventFileName) ? currentDocumentPath : eventFileName);
        return path is null ? null : new(documentSerial, path);
    }

    public string? Confirm(uint documentSerial, string? finalizedDocumentPath)
    {
        var path = NativePath(finalizedDocumentPath);
        return documentSerial == DocumentSerial && path is not null &&
            SessionHistoryStore.DocumentKey(path) == SessionHistoryStore.DocumentKey(DocumentPath) ? DocumentPath : null;
    }

    private static string? NativePath(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
            var fullPath = Path.GetFullPath(path);
            return Path.GetExtension(fullPath).Equals(".3dm", StringComparison.OrdinalIgnoreCase) ? fullPath : null;
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or IOException) { return null; }
    }
}
