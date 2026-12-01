namespace MikiRhino.Tools.Project.Models;

public sealed record RenderCapturePlan(string OutputDirectory, string FilePrefix, int Width, int Height,
    bool Overwrite, IReadOnlyList<string> Views);
