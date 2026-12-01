using System.Text;
using System.Text.RegularExpressions;

namespace MikiRhino.Tools.Sync.Engines;

internal static class SyncNaming
{
    public static string Clean(string value, string fallback)
    {
        var result = new StringBuilder();
        foreach (var character in value.Normalize(NormalizationForm.FormKC))
            if (char.IsLetterOrDigit(character)) result.Append(char.ToLowerInvariant(character));
            else if (result.Length > 0 && result[^1] != '-') result.Append('-');
        var name = result.ToString().Trim('-');
        return name.Length == 0 ? fallback : name[..Math.Min(name.Length, 160)];
    }

    public static string Layer(string name, string preset)
    {
        var clean = Clean(name, "layer");
        var upper = clean.ToUpperInvariant();
        if (preset == "clean") return clean;
        if (preset == "iso13567") return upper.StartsWith("A-", StringComparison.Ordinal) && upper.EndsWith("-M", StringComparison.Ordinal)
            ? upper : "A-" + upper + "-M";
        if (Regex.IsMatch(upper, "^[A-Z]-[A-Z0-9]{4}(?:-[A-Z0-9]+)*$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100))) return upper;
        var major = upper.Contains("WALL", StringComparison.Ordinal) ? "WALL" :
            upper.Contains("FLOOR", StringComparison.Ordinal) || upper.Contains("SLAB", StringComparison.Ordinal) ? "FLOR" :
            upper.Contains("DOOR", StringComparison.Ordinal) ? "DOOR" :
            upper.Contains("GLAZ", StringComparison.Ordinal) || upper.Contains("WINDOW", StringComparison.Ordinal) ? "GLAZ" : "GENR";
        return "A-" + major + "-" + upper;
    }
}
