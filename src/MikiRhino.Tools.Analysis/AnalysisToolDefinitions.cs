using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Analysis.Localization;

namespace MikiRhino.Tools.Analysis;

public static class AnalysisToolDefinitions
{
    private static object Number(double min, double max) => new { type = "number", minimum = min, maximum = max };
    private static object Integer(int min, int max) => new { type = "integer", minimum = min, maximum = max };
    private static object ArrayOf(object items, int min, int max) => new { type = "array", minItems = min, maxItems = max, items };
    private static object Object(object properties, params string[] required) => new { type = "object", properties, required, additionalProperties = false };
    private static readonly object Name = new { type = "string", minLength = 1, maxLength = 64 };
    private static readonly object Scalar = Number(-1e12, 1e12);
    private static readonly object Xyz = Object(new { x = Scalar, y = Scalar, z = Scalar }, "x", "y", "z");
    private static readonly object Samples = ArrayOf(Object(new { id = Name, position = Xyz, normal = Xyz }, "id", "position", "normal"), 1, 2500);
    private static readonly JsonElement Solar = JsonSerializer.SerializeToElement(Object(new
    {
        latitudeDeg = Number(-85, 85), longitudeDeg = Number(-180, 180), utcOffsetHours = Number(-14, 14), year = Integer(1901, 2099),
        month = Integer(1, 12), day = Integer(1, 31), startHour = Integer(0, 23), endHour = Integer(0, 24),
        stepMinutes = new { type = "integer", @enum = new[] { 15, 30, 60 } }, requiredHours = Number(0, 24), samplePoints = Samples
    }, "latitudeDeg", "longitudeDeg", "utcOffsetHours", "month", "day", "startHour", "endHour", "stepMinutes", "requiredHours", "samplePoints"));
    private static readonly JsonElement View = JsonSerializer.SerializeToElement(Object(new
    {
        samplePoints = Samples, rayCount = Integer(16, 64), targetLandmarks = ArrayOf(Xyz, 0, 32)
    }, "samplePoints"));
    private static readonly JsonElement Goal = JsonSerializer.SerializeToElement(Object(new
    {
        targetId = Name, rhinoDocumentSerial = new { type = "string", minLength = 1, maxLength = 10 },
        parameters = ArrayOf(Object(new { name = Name, min = Scalar, max = Scalar, step = Number(1e-12, 1e12) }, "name","min","max","step"), 1, 12),
        constraints = ArrayOf(Object(new { metricName = Name, minValue = Scalar, maxValue = Scalar, targetValue = Scalar,
            weight = new { type = "number", exclusiveMinimum = 0, maximum = 1e6 } }, "metricName"), 1, 16),
        optionCount = Integer(2,4), maxEvaluations = Integer(4,64), seed = Integer(int.MinValue, int.MaxValue), presentOptions = new { type = "boolean" }
    }, "targetId", "parameters", "constraints"));

    public static IReadOnlyList<ToolDescriptor> ForLocale(string locale = "en") =>
    [
        new("analysis_solar_hours", AnalysisI18n.Text("analysis.solar", locale), Solar, ReadOnly: true),
        new("analysis_view_quality", AnalysisI18n.Text("analysis.view", locale), View, ReadOnly: true),
        new("parametric_goal_seek", AnalysisI18n.Text("analysis.goal", locale), Goal, ReadOnly: false)
    ];
}
