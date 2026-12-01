using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MikiRhino.Tools.Toolkit.Localization;
using MikiRhino.Tools.Toolkit.Models;

namespace MikiRhino.Tools.Toolkit.Engines;

public static class CadCleanupAndBomEngine
{
    public static CleanupResult Clean(IReadOnlyList<CurvePolyline> curves, double toleranceM, double closeToleranceM, string locale = "en", CancellationToken cancellationToken = default)
    {
        if (curves.Count is < 1 or > 4000 || !double.IsFinite(toleranceM) || toleranceM <= 0 ||
            !double.IsFinite(closeToleranceM) || closeToleranceM < toleranceM || curves.Sum(p => (long)p.VerticesM.Count) > 20000 ||
            curves.Any(p => p.VerticesM.Count < 2 || p.VerticesM.Any(v => !v.IsFinite))) throw ToolkitI18n.Error("toolkit.invalid", locale);
        var accepted = new List<SegmentM>(); var output = new List<CurvePolyline>(); var flattened = 0; var removed = 0; var closed = 0;
        foreach (var curve in curves.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (curve.VerticesM.Any(p => p.Z != 0)) flattened++;
            var points = curve.VerticesM.Select(p => p with { Z = 0 }).ToList();
            if (curve.Closed && (points[^1] - points[0]).Length > toleranceM) points.Add(points[0]);
            else if (points.Count >= 3 && (points[^1] - points[0]).Length <= closeToleranceM)
            {
                if (!curve.Closed) closed++;
                points[^1] = points[0];
            }
            var pieces = new List<List<PointM>>(); List<PointM>? current = null;
            for (var i = 1; i < points.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var start = points[i - 1]; var end = points[i]; var length = (end - start).Length;
                if (length <= toleranceM) { removed++; continue; }
                var direction = (end - start) / length; var intervals = new List<(double A, double B)> { (0, length) };
                foreach (var segment in accepted)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (PointM.Cross(segment.StartM - start, direction).Length > toleranceM ||
                        PointM.Cross(segment.EndM - start, direction).Length > toleranceM) continue;
                    var a = PointM.Dot(segment.StartM - start, direction); var b = PointM.Dot(segment.EndM - start, direction);
                    if (a > b) (a, b) = (b, a);
                    var next = new List<(double A, double B)>();
                    foreach (var interval in intervals)
                    {
                        if (b <= interval.A || a >= interval.B) { next.Add(interval); continue; }
                        if (a - interval.A > toleranceM) next.Add((interval.A, Math.Min(a, interval.B)));
                        if (interval.B - b > toleranceM) next.Add((Math.Max(b, interval.A), interval.B));
                    }
                    intervals = next;
                    if (intervals.Count == 0) break;
                }
                if (intervals.Sum(p => p.B - p.A) < length - toleranceM) removed++;
                foreach (var (a, b) in intervals)
                {
                    var p = start + direction * a; var q = start + direction * b;
                    if (current is null || (current[^1] - p).Length > toleranceM) { current = [p]; pieces.Add(current); }
                    current.Add(q); accepted.Add(new(p, q));
                }
                if (intervals.Count == 0 || intervals[^1].B < length - toleranceM) current = null;
            }
            foreach (var piece in pieces)
            {
                var isClosed = piece.Count >= 4 && (piece[0] - piece[^1]).Length <= toleranceM;
                if (isClosed) piece[^1] = piece[0];
                output.Add(new(curve.Id, piece, isClosed));
            }
        }
        return new(output, flattened, removed, closed);
    }

    /// <summary>Translation-invariant, reversal-invariant signature; closed loops are also invariant to start vertex.</summary>
    public static string ShapeSignature(IReadOnlyList<PointM> points, double toleranceM, bool closed = false, string locale = "en")
    {
        if (points.Count is < 1 or > 20000 || points.Any(p => !p.IsFinite) || !double.IsFinite(toleranceM) || toleranceM <= 0)
            throw ToolkitI18n.Error("toolkit.invalid", locale);
        var min = new PointM(points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z));
        string Quantize(double value)
        {
            var quantized = Math.Round(value / toleranceM, MidpointRounding.AwayFromZero);
            if (!double.IsFinite(quantized) || Math.Abs(quantized) > 9e15) throw ToolkitI18n.Error("toolkit.invalid", locale);
            return quantized.ToString("0", CultureInfo.InvariantCulture);
        }
        var values = points.Select(p => { var q = p - min; return $"{Quantize(q.X)},{Quantize(q.Y)},{Quantize(q.Z)}"; }).ToList();
        if (closed && values.Count > 1 && values[0] == values[^1]) values.RemoveAt(values.Count - 1);
        var alternatives = new List<string>();
        foreach (var sequence in new[] { values.ToArray(), values.AsEnumerable().Reverse().ToArray() })
        {
            if (!closed) alternatives.Add(string.Join(";", sequence));
            else
            {
                // Only lexicographically minimal vertices can begin the canonical rotation.
                var smallest = sequence.Min(StringComparer.Ordinal)!;
                for (var i = 0; i < sequence.Length; i++) if (sequence[i] == smallest)
                    alternatives.Add(string.Join(";", sequence.Skip(i).Concat(sequence.Take(i))));
            }
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes((closed ? "closed:" : "open:") + alternatives.Min(StringComparer.Ordinal))));
    }

    public static IReadOnlyList<BlockGroup> GroupBlocks(IReadOnlyList<BlockPart> parts, string locale = "en")
    {
        if (parts.Count is < 1 or > 4000 || parts.Any(p => string.IsNullOrWhiteSpace(p.Id) || string.IsNullOrWhiteSpace(p.ShapeSignature) || !p.OriginM.IsFinite) ||
            parts.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != parts.Count) throw ToolkitI18n.Error("toolkit.invalid", locale);
        return parts.GroupBy(p => p.ShapeSignature, StringComparer.Ordinal).Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new BlockGroup(g.Key, g.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray())).ToArray();
    }

    public static IReadOnlyList<BomRow> Aggregate(IReadOnlyList<BomPart> parts, string locale = "en")
    {
        if (parts.Count > 20000 || parts.Any(p => p.Key is null || p.Category is null || p.Layer is null || p.Level is null || p.Material is null ||
            Invalid(p.LengthM) || Invalid(p.AreaM2) || Invalid(p.VolumeM3)))
            throw ToolkitI18n.Error("toolkit.invalid", locale);
        var rows = parts.GroupBy(p => (p.Key, p.Category, p.Layer, p.Level, p.Material)).Select(g => new BomRow(g.Key.Key, g.Key.Category,
            g.Key.Layer, g.Key.Level, g.Key.Material, g.Count(), Sum(g.Select(p => p.LengthM)), Sum(g.Select(p => p.AreaM2)), Sum(g.Select(p => p.VolumeM3))))
            .OrderBy(p => p.Key, StringComparer.Ordinal).ThenBy(p => p.Category, StringComparer.Ordinal).ThenBy(p => p.Layer, StringComparer.Ordinal)
            .ThenBy(p => p.Level, StringComparer.Ordinal).ThenBy(p => p.Material, StringComparer.Ordinal).ToArray();
        if (rows.Any(p => Invalid(p.LengthM) || Invalid(p.AreaM2) || Invalid(p.VolumeM3))) throw ToolkitI18n.Error("toolkit.invalid", locale);
        return rows;
    }

    private static bool Invalid(double? value) => value.HasValue && (!double.IsFinite(value.Value) || value.Value < 0);
    private static double? Sum(IEnumerable<double?> values) { var all = values.ToArray(); return all.Any(v => !v.HasValue) ? null : all.Sum(v => v!.Value); }

    public static string CsvCell(string value)
    {
        // Neutralize both a dangerous first character and formulas hidden behind whitespace/control characters.
        var start = value.AsSpan().TrimStart();
        if (value.Length > 0 && (value[0] is '\t' or '\r' || start.Length > 0 && start[0] is '=' or '+' or '-' or '@')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
    public static string ToCsv(IReadOnlyList<BomRow> rows)
    {
        var result = new StringBuilder("\"Key\",\"Category\",\"Layer\",\"Level\",\"Material\",\"Count\",\"LengthM\",\"AreaM2\",\"VolumeM3\"\r\n");
        foreach (var row in rows)
        {
            var cells = new[] { row.Key, row.Category, row.Layer, row.Level, row.Material }.Select(CsvCell)
                .Concat(new[] { row.Count.ToString(CultureInfo.InvariantCulture), row.LengthM?.ToString("G17", CultureInfo.InvariantCulture) ?? "",
                    row.AreaM2?.ToString("G17", CultureInfo.InvariantCulture) ?? "", row.VolumeM3?.ToString("G17", CultureInfo.InvariantCulture) ?? "" }.Select(CsvCell));
            result.AppendJoin(',', cells).Append("\r\n");
        }
        return result.ToString();
    }
    public static string ToJson(IReadOnlyList<BomRow> rows) => JsonSerializer.Serialize(rows, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });

    public static string Export(string workspace, string relativePath, IReadOnlyList<BomRow> rows, string locale = "en")
    {
        var path = ResolveExportPath(workspace, relativePath, locale);
        var extension = Path.GetExtension(path);
        var content = extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) ? ToCsv(rows) : ToJson(rows);
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, ".miki-bom-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) { writer.Write(content); writer.Flush(); stream.Flush(true); }
            ResolveExportPath(workspace, relativePath, locale);
            File.Move(temporary, path, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return path;
    }
    private static string ResolveExportPath(string workspace, string relative, string locale)
    {
        if (!Path.IsPathFullyQualified(workspace) || !Directory.Exists(workspace) || string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) ||
            relative.Any(c => char.IsControl(c) || c is ':' or '\\') || relative.Split('/').Any(p => p is "" or "." or ".." || Reserved(p) || p.EndsWith('.') || p.EndsWith(' ') || p.IndexOfAny(['<', '>', '"', '|', '?', '*']) >= 0))
            throw ToolkitI18n.Error("toolkit.path", locale);
        var root = Path.GetFullPath(workspace); var path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) ||
            Path.GetExtension(path).ToLowerInvariant() is not (".csv" or ".json") || File.Exists(path) || Directory.Exists(path)) throw ToolkitI18n.Error("toolkit.path", locale);
        // Validate every existing ancestor, including ancestors of the configured root and dangling links.
        for (FileSystemInfo? current = new FileInfo(path); current is not null; current = Parent(current))
            if (current.LinkTarget is not null || (current.Exists && current.Attributes.HasFlag(FileAttributes.ReparsePoint))) throw ToolkitI18n.Error("toolkit.path", locale);
        if (!Directory.Exists(Path.GetDirectoryName(path))) throw ToolkitI18n.Error("toolkit.path", locale);
        return path;
    }
    private static bool Reserved(string segment)
    {
        var stem=segment.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length==4 && (stem.StartsWith("COM",StringComparison.Ordinal) || stem.StartsWith("LPT",StringComparison.Ordinal)) && "123456789¹²³".Contains(stem[3]);
    }
    private static DirectoryInfo? Parent(FileSystemInfo info) => info switch { DirectoryInfo directory => directory.Parent, FileInfo file => file.Directory, _ => null };
}
