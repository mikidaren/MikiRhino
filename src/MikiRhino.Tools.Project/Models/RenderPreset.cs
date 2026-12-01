namespace MikiRhino.Tools.Project.Models;

public sealed record RenderPreset(string Id, string DisplayMode);
public sealed record CameraPreset(string Id, double X, double Y, double Z, bool Perspective = false);
