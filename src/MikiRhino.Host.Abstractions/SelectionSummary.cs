using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using MikiRhino.Host.Abstractions.Localization;

namespace MikiRhino.Host.Abstractions;

/// <summary>A bounded immutable snapshot. Counts describe the entire selection, including omitted IDs.</summary>
public sealed record SelectionSummary
{
    public const int MaximumObjectIds = 64;
    public const int MaximumLabelLength = 120;
    public static SelectionSummary Empty { get; } = new(0, [], false, new Dictionary<string, int>(), []);
    private readonly double[]? _bounds;
    public int Count { get; }
    public IReadOnlyList<Guid> ObjectIds { get; }
    public bool Truncated { get; }
    public IReadOnlyDictionary<string, int> GeometryCountsByType { get; }
    public IReadOnlyList<string> LayerNames { get; }
    public double[]? BoundingBoxMinMaxM => _bounds?.ToArray();

    public SelectionSummary(int Count, IReadOnlyList<Guid> ObjectIds, bool Truncated,
        IReadOnlyDictionary<string, int> GeometryCountsByType, IReadOnlyList<string> LayerNames, double[]? BoundingBoxMinMaxM = null)
    {
        ArgumentNullException.ThrowIfNull(ObjectIds);
        ArgumentNullException.ThrowIfNull(GeometryCountsByType);
        ArgumentNullException.ThrowIfNull(LayerNames);
        if (Count < 0 || ObjectIds.Count > Count || ObjectIds.Any(id => id == Guid.Empty) ||
            ObjectIds.Distinct().Count() != ObjectIds.Count || GeometryCountsByType.Count > MaximumObjectIds ||
            GeometryCountsByType.Values.Any(n => n <= 0) || GeometryCountsByType.Values.Sum(n => (long)n) != Count ||
            BoundingBoxMinMaxM is { } b && (b.Length != 6 || b.Any(n => !double.IsFinite(n)) ||
                b[0] > b[3] || b[1] > b[4] || b[2] > b[5]) ||
            Count == 0 && (LayerNames.Count != 0 || BoundingBoxMinMaxM is not null)) throw HostI18n.Error("host.selection.invalid");
        var types = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (name, count) in GeometryCountsByType)
        {
            var label = CleanLabel(name);
            if (label.Length == 0) throw HostI18n.Error("host.selection.invalid");
            types[label] = checked(types.GetValueOrDefault(label) + count);
        }
        this.Count = Count;
        this.ObjectIds = Array.AsReadOnly(ObjectIds.Take(MaximumObjectIds).ToArray());
        this.Truncated = Truncated || Count > this.ObjectIds.Count || LayerNames.Count > MaximumObjectIds;
        this.GeometryCountsByType = new ReadOnlyDictionary<string, int>(types);
        this.LayerNames = Array.AsReadOnly(LayerNames.Select(name => CleanLabel(name)).Where(name => name.Length > 0)
            .Distinct(StringComparer.Ordinal).Take(MaximumObjectIds).ToArray());
        _bounds = BoundingBoxMinMaxM?.ToArray();
    }

    public static string CleanLabel(string? value, int maximumLength = MaximumLabelLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumLength, 1);
        var text = new string((value ?? string.Empty).Select(c => char.IsControl(c) ||
            char.GetUnicodeCategory(c) == UnicodeCategory.Format ? ' ' : c).ToArray()).Trim();
        if (text.Length <= maximumLength) return text;
        var length = maximumLength - 1;
        if (length > 0 && char.IsHighSurrogate(text[length - 1])) length--;
        return text[..length] + "…";
    }
}

public static class SelectionPromptContext
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Prepend(string prompt, SelectionSummary selection, bool includeSelection, string locale = "en") =>
        !includeSelection || selection.Count == 0 ? prompt : HostI18n.Text("host.selection.context", locale) + "\n" +
            JsonSerializer.Serialize(selection, Json) + "\n\n" + prompt;
}
