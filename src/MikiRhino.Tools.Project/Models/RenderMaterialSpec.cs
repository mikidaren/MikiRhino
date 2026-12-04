using System.Text.Json;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.Tools.Project.Models;

/// <summary>Material values are independent of Rhino and validated before document writes.</summary>
public sealed record RenderMaterialSpec(string Name, string BaseColorHex, double Roughness, double Metallic, double Opacity, double Ior)
{
    public static RenderMaterialSpec Read(JsonElement args)
    {
        var schema = ProjectAndRenderToolDefinitions.ForLocale().Single(t => t.Name == "render_assign_pbr_material").Parameters;
        if (!ToolArgumentValidator.IsValid(args, schema)) throw Invalid();
        string? Text(string key) => args.TryGetProperty(key, out var value) ? value.GetString() : null;
        double Number(string key, double fallback) => args.TryGetProperty(key, out var value) ? value.GetDouble() : fallback;
        var preset = Text("preset") ?? "white-concrete";
        RenderMaterialSpec defaults = preset switch
        {
            "curtain-glass" => new RenderMaterialSpec(preset, "#A8C7D4", .12, 0, .20, 1.52),
            "white-concrete" => new(preset, "#E9E7E0", .72, 0, 1, 1.5),
            "dark-metal" => new(preset, "#333A40", .26, .9, 1, 1.5),
            "balustrade-glass" => new(preset, "#C4E0E4", .08, 0, .12, 1.52),
            "context-mass" => new(preset, "#C5C4BF", .8, 0, 1, 1.5),
            "asphalt" => new(preset, "#424447", .92, 0, 1, 1.5),
            "park" => new(preset, "#658B54", .9, 0, 1, 1.5),
            "water" => new(preset, "#508AA0", .10, 0, .7, 1.333),
            _ => throw Invalid()
        };
        var name = Text("name") ?? defaults.Name;
        var color = (Text("baseColorHex") ?? defaults.BaseColorHex).ToUpperInvariant();
        if (name.Any(char.IsControl) || color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))
            throw Invalid();
        return new(name, color, Number("roughness", defaults.Roughness), Number("metallic", defaults.Metallic),
            Number("opacity", defaults.Opacity), Number("ior", defaults.Ior));
    }

    private static InvalidDataException Invalid() => new("project.invalidMaterial");
}
