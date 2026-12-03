using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project.Engines;

namespace MikiRhino.Tools.Project.Models;

public sealed record RenderViewPoint(double X, double Y, double Z);
public sealed record RenderViewRequest(string? Style, string? Camera, RenderViewPoint? Location,
    RenderViewPoint? Target, double? LensMm, string? SaveNamedView)
{
    public static RenderViewRequest Read(JsonElement args)
    {
        var schema = ProjectAndRenderToolDefinitions.ForLocale().Single(t => t.Name == "render_apply_viewport_style").Parameters;
        if (!ToolArgumentValidator.IsValid(args, schema)) throw Invalid();
        string? Text(string key) => args.TryGetProperty(key, out var value) ? value.GetString() : null;
        RenderViewPoint? Point(string key) => args.TryGetProperty(key, out var v) ?
            new(v.GetProperty("x").GetDouble(), v.GetProperty("y").GetDouble(), v.GetProperty("z").GetDouble()) : null;
        var result = new RenderViewRequest(Text("style"), Text("camera"), Point("location"), Point("target"),
            args.TryGetProperty("lensMm", out var lens) ? lens.GetDouble() : null, Text("saveNamedView"));
        if (result.Style is null && result.Camera is null && result.Location is null && result.Target is null &&
            result.LensMm is null && result.SaveNamedView is null) throw Invalid();
        if (result.Location is not null && result.Location == result.Target) throw Invalid();
        if (result.SaveNamedView is { } name && (name.Any(char.IsControl) ||
            name.IndexOfAny(['/', '\\', '<', '>', ':', '"', '|', '?', '*']) >= 0 || name.EndsWith('.') || name.EndsWith(' ') ||
            name.Equals("active", StringComparison.OrdinalIgnoreCase) ||
            RenderPresetCatalog.Cameras.Any(c => c.Id.Equals(name, StringComparison.OrdinalIgnoreCase)))) throw Invalid();
        return result;
    }

    private static InvalidDataException Invalid() => new("project.invalidCapture");
}
