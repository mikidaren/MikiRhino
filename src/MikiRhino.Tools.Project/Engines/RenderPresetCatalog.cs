using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Tools.Project.Engines;

public static class RenderPresetCatalog
{
    public static IReadOnlyList<RenderPreset> Styles { get; } = Array.AsReadOnly<RenderPreset>(
        [new("clay", "Monochrome"), new("arctic", "Arctic"), new("diagram-pen", "Pen"), new("shaded", "Shaded"), new("rendered", "Rendered")]);
    // Vectors point from the target towards the camera in world coordinates; north is +Y.
    public static IReadOnlyList<CameraPreset> Cameras { get; } = Array.AsReadOnly<CameraPreset>(
        [new("iso-ne", 1, 1, 1), new("iso-sw", -1, -1, 1), new("eye-level", 0, -1, 0, true), new("top-plan", 0, 0, 1),
        new("elevation-n", 0, 1, 0), new("elevation-s", 0, -1, 0), new("elevation-e", 1, 0, 0), new("elevation-w", -1, 0, 0)]);

    public static string[] OutputPaths(string root, RenderCapturePlan plan)
    {
        if (plan.Width is < 64 or > 4096 || plan.Height is < 64 or > 4096 ||
            plan.Views.Count is < 1 or > 32 || plan.Views.Distinct(StringComparer.OrdinalIgnoreCase).Count() != plan.Views.Count ||
            !SafeName(plan.FilePrefix)) throw new InvalidDataException("project.invalidCapture");
        var paths = new List<string>();
        foreach (var view in plan.Views)
        {
            if (!SafeName(view)) throw new InvalidDataException("project.invalidCapture");
            var name = $"{plan.FilePrefix}-{view}.png";
            var path = ProjectPath.Resolve(root, plan.OutputDirectory == "." ? name : $"{plan.OutputDirectory}/{name}");
            if (!plan.Overwrite && File.Exists(path)) throw new IOException("project.exists");
            paths.Add(path);
        }
        return paths.ToArray();
    }

    private static bool SafeName(string value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 100 &&
        value.IndexOfAny(['/', '\\']) < 0;
}
