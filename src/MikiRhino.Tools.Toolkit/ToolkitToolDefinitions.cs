using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Toolkit.Localization;

namespace MikiRhino.Tools.Toolkit;

public static class ToolkitToolDefinitions
{
    private static object Number(double min, double max) => new { type = "number", minimum = min, maximum = max };
    private static object Integer(int min, int max) => new { type = "integer", minimum = min, maximum = max };
    private static object Enum(params string[] values) => new { type = "string", @enum = values };
    private static readonly object Boolean = new { type = "boolean" };
    private static readonly object Id = new { type = "string", format = "uuid", minLength = 36, maxLength = 36 };
    private static readonly object Ids = new { type = "array", items = Id, minItems = 1, maxItems = 4000, uniqueItems = true };
    private static readonly object Point = Object(new { x = Number(-1e12, 1e12), y = Number(-1e12, 1e12), z = Number(-1e12, 1e12) }, "x", "y", "z");
    private static object Object(object properties, params string[] required) => new { type = "object", properties, required, additionalProperties = false };
    private static JsonElement Schema(object properties, params string[] required) => JsonSerializer.SerializeToElement(Object(properties, required));
    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en") =>
    [
        new("toolkit_panelize_surface", ToolkitI18n.Text("toolkit.panelize", locale), Schema(new { objectId = Id, uCount = Integer(1,80), vCount = Integer(1,80),
            pattern = Enum("Quad", "Diagrid", "Hexagonal", "Staggered", "SpaceTruss"), frameOffsetM = Number(0,1e6), trussDepthM = Number(1e-9,1e6), maxDeviationMm = Number(0,1e6), commit = Boolean }, "objectId", "uCount", "vCount"), WriteFlag: "commit"),
        new("toolkit_audit_panel_planarity", ToolkitI18n.Text("toolkit.audit", locale), Schema(new { objectIds = Ids, maxDeviationMm = Number(0,1e6) }, "objectIds"), ReadOnly: true),
        new("toolkit_exploded_axon", ToolkitI18n.Text("toolkit.explode", locale), Schema(new { objectIds = Ids, groupBy = Enum("LevelZ","Layer","Category"), direction = Enum("VerticalZ","Triaxial"),
            distanceM = Number(1e-9,1e6), levelToleranceM = Number(1e-9,1e6), commit = Boolean, previewOnly = Boolean, restore = Boolean }), WriteFlag: "commit"),
        new("toolkit_set_axon_camera", ToolkitI18n.Text("toolkit.camera", locale), Schema(new { preset = Enum("Isometric","Military","Dimetric"), quadrant = Enum("Northeast","Southeast","Southwest","Northwest"),
            targetM = Point, distanceM = Number(1e-9,1e12) }, "preset"), ReadOnly: true),
        new("toolkit_clean_cad_curves", ToolkitI18n.Text("toolkit.clean", locale), Schema(new { objectIds = Ids, toleranceM = Number(1e-12,1e6), closeToleranceM = Number(1e-12,1e6) }, "objectIds"), Destructive: true),
        new("toolkit_deduplicate_blocks", ToolkitI18n.Text("toolkit.blocks", locale), Schema(new { objectIds = Ids, toleranceM = Number(1e-12,1e6) }, "objectIds"), Destructive: true),
        new("toolkit_export_bom", ToolkitI18n.Text("toolkit.bom", locale), Schema(new { objectIds = Ids, relativePath = new { type = "string", minLength = 1, maxLength = 512 } }, "objectIds", "relativePath"), ReadOnly: true),
        new("toolkit_build_terrain_mesh", ToolkitI18n.Text("toolkit.terrain", locale), Schema(new { objectIds = Ids, pointsM = new { type = "array", items = Point, minItems = 3, maxItems = 10000 } })),
        new("toolkit_slice_laser_contours", ToolkitI18n.Text("toolkit.slice", locale), Schema(new { meshObjectId = Id, minElevationM = Number(-1e12,1e12), maxElevationM = Number(-1e12,1e12),
            scaleDenominator = Number(1e-9,1e6), boardThicknessMm = Number(1,10), sheetWidthMm = Number(1e-9,1e6), sheetHeightMm = Number(1e-9,1e6), gapMm = Number(0,1e6), commit = Boolean },
            "meshObjectId", "minElevationM", "maxElevationM"), WriteFlag: "commit")
    ];
}
