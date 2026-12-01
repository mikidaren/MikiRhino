using System.Text;

namespace MikiRhino.Tools.Grasshopper.Engines;

public static class GhPythonSource
{
    /// <summary>Bind before execution while preserving the user module's docstring, future imports and GH language header.</summary>
    public static string Bind(string source, string binding)
    {
        // The RhinoCode host reads the shebang and package directives before it invokes Python.
        using var reader = new StringReader(source);
        var prefix = new StringBuilder();
        while (reader.ReadLine() is { } line && (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')))
            prefix.Append(line).Append('\n');
        var literal = source.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"\"\"", "\\\"\\\"\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal);
        // The two delimiter newlines keep a module ending in quotes or backslashes unambiguous.
        return prefix.Append(binding).Append("\nexec(compile(\"\"\"\n").Append(literal)
            .Append("\n\"\"\"[1:-1], '<MikiRhino>', 'exec'), globals(), locals())\n").ToString();
    }
}
