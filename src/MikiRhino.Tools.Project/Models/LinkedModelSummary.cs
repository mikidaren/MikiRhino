namespace MikiRhino.Tools.Project.Models;

public sealed record LinkedModelSummary(string RelativePath, string Units, int LayerCount,
    IReadOnlyDictionary<string, int> ObjectCountsByType, double[]? BoundingBoxMinMax, bool Truncated = false);
public sealed record LinkedContext(IReadOnlyList<LinkedModelSummary> Entries, bool Truncated);
