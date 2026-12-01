using System.Text;
using System.Text.Json;
using MikiRhino.Tools.Grasshopper.Localization;

namespace MikiRhino.Tools.Grasshopper.Serialization;

public sealed class GhOutputBudget(string locale = "en")
{
    public const int MaximumOutputBytes = 1024 * 1024;
    public const int MaximumSourceCharacters = 262144;
    private int _remaining = MaximumOutputBytes;

    public string Text(string value, int maximumCharacters)
    {
        if (value.Length > maximumCharacters || (_remaining -= Encoding.UTF8.GetByteCount(value)) < 0)
            throw GhI18n.Error("gh.graphTooLarge", locale);
        return value;
    }

    public static string Serialize(object value, JsonSerializerOptions options, string locale = "en")
    {
        var json = JsonSerializer.Serialize(value, options);
        if (Encoding.UTF8.GetByteCount(json) > MaximumOutputBytes) throw GhI18n.Error("gh.graphTooLarge", locale);
        return json;
    }
}
