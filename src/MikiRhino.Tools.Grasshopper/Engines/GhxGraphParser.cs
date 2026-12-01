using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MikiRhino.Tools.Grasshopper.Localization;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Engines;

/// <summary>Reads GH_IO chunks/items without loading Grasshopper or deserializing executable components.</summary>
public sealed class GhxGraphParser
{
    public const int MaximumCharacters = 16 * 1024 * 1024;
    public const int MaximumComponents = 10000;
    public const int MaximumDepth = 64;
    public static readonly Guid SliderType = new("57da07bd-ecab-415d-9d86-af36d7073abc");
    public static readonly Guid PanelType = new("59e0b89a-e487-49f8-bab8-b5bab16be14c");
    public static readonly Guid ToggleType = new("2e78987b-9dfb-42a2-8b76-3923ac8bd91a");

    public GhGraphSnapshot ParseBytes(byte[] data, string locale = "en")
    {
        ArgumentNullException.ThrowIfNull(data);
        var prefix = data.AsSpan();
        while (!prefix.IsEmpty && prefix[0] is 9 or 10 or 13 or 32) prefix = prefix[1..];
        var xml = prefix.StartsWith("<"u8) || prefix.StartsWith(new byte[] { 0xef, 0xbb, 0xbf }) ||
            prefix.StartsWith(new byte[] { 0xff, 0xfe }) || prefix.StartsWith(new byte[] { 0xfe, 0xff });
        using var stream = new MemoryStream(data, writable: false);
        return xml ? ReadXml(stream, locale) : new GhBinaryArchiveReader().Read(stream, locale);
    }

    private GhGraphSnapshot ReadXml(Stream stream, string locale)
    {
        if (stream.Length > MaximumCharacters * 4L) throw GhI18n.Error("gh.archiveTooLarge", locale);
        try
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
            var buffer = new char[Math.Min(stream.Length, MaximumCharacters) + 1];
            var length = reader.ReadBlock(buffer, 0, buffer.Length);
            return Parse(new string(buffer, 0, length), locale);
        }
        catch (DecoderFallbackException) { throw GhI18n.Error("gh.invalidArchive", locale); }
    }

    public GhGraphSnapshot ParseFile(string path, string locale = "en")
    {
        try
        {
            var extension = Path.GetExtension(path);
            if (!Path.IsPathFullyQualified(path) || path.Split('/', '\\').Contains("..", StringComparer.Ordinal) ||
                !(extension.Equals(".ghx", StringComparison.OrdinalIgnoreCase) || extension.Equals(".gh", StringComparison.OrdinalIgnoreCase)))
                throw GhI18n.Error("gh.fileUnavailable", locale);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var graph = extension.Equals(".gh", StringComparison.OrdinalIgnoreCase)
                ? new GhBinaryArchiveReader().Read(stream, locale) : ReadXml(stream, locale);
            return graph with { DefinitionPath = Path.GetFullPath(path) };
        }
        catch (DecoderFallbackException) { throw GhI18n.Error("gh.invalidArchive", locale); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { throw GhI18n.Error("gh.fileUnavailable", locale); }
    }

    public GhGraphSnapshot Parse(string xml, string locale = "en")
    {
        try { return ReadArchive(LoadArchive(xml, locale), locale); }
        catch (Exception error) when (error is XmlException or FormatException or OverflowException)
        { throw GhI18n.Error("gh.invalidArchive", locale); }
    }

    internal static XDocument LoadArchive(string xml, string locale)
    {
        if (xml is null) throw GhI18n.Error("gh.invalidArchive", locale);
        if (xml.Length > MaximumCharacters) throw GhI18n.Error("gh.archiveTooLarge", locale);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null,
            MaxCharactersInDocument = MaximumCharacters, MaxCharactersFromEntities = 0,
            IgnoreComments = true, IgnoreProcessingInstructions = true
        };
        try
        {
            // Bound nesting before constructing an XML tree, including unrecognized archive content.
            using (var bounded = XmlReader.Create(new StringReader(xml), settings))
            {
                var elements = 0;
                while (bounded.Read())
                    if (bounded.Depth > MaximumDepth || bounded.NodeType == XmlNodeType.Element && ++elements > 200000)
                        throw GhI18n.Error("gh.archiveTooLarge", locale);
            }
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            return XDocument.Load(reader, LoadOptions.None);
        }
        catch (Exception error) when (error is XmlException or FormatException or OverflowException)
        { throw GhI18n.Error("gh.invalidArchive", locale); }
    }

    internal static GhGraphSnapshot ReadArchive(XDocument xml, string locale)
    {
        var root = xml.Root;
        if (root?.Name != "Archive") throw new FormatException();
        var definition = Chunk(root, "Definition") ?? throw new FormatException();
        var objectTable = Chunk(definition, "DefinitionObjects") ?? throw new FormatException();
        var objects = Chunks(objectTable).Where(node => Name(node) == "Object").ToArray();
        if (objects.Length > MaximumComponents) throw GhI18n.Error("gh.archiveTooLarge", locale);
        if (Int(Item(objectTable, "ObjectCount")) != objects.Length) throw new FormatException();
        var components = new List<GhComponent>();
        var parameters = new List<GhParameterControl>();
        var diagnostics = new List<GhDiagnostic>();
        var ports = new List<(XElement Chunk, Guid Owner)>();
        var owners = new Dictionary<Guid, Guid>();
        var groups = new List<GhCanvasGroup>();
        var groupMembership = new Dictionary<Guid, (string Id, string Title)>();
        var nodeIds = new Dictionary<Guid, string>();
        foreach (var obj in objects)
        {
            var container = Chunk(obj, "Container") ?? throw new FormatException();
            var id = Id(Item(container, "InstanceGuid"));
            if (!owners.TryAdd(id, id)) throw new FormatException();
            var type = Id(Item(obj, "GUID"));
            var nickname = Item(container, "NickName") ?? "";
            if (type == GhComponentCatalog.GroupType)
            {
                var groupId = Item(container, "MikiStageId") ?? id.ToString("D");
                var members = Items(container).Where(i => Name(i) == "ID").ToArray();
                if (Int(Item(container, "ID_Count")) != members.Length) throw new FormatException();
                var memberIds = members.Select(member => Id(member.Value)).ToArray();
                var rect = Items(Chunk(container, "Attributes")).FirstOrDefault(i => Name(i) == "Bounds");
                groups.Add(new(id, nickname, memberIds, rect is null ? null : new(Coordinate(rect, "X")!.Value,
                    Coordinate(rect, "Y")!.Value, Coordinate(rect, "W")!.Value, Coordinate(rect, "H")!.Value), GroupArgb(container)));
                foreach (var member in memberIds) groupMembership.TryAdd(member, (groupId, nickname));
                continue;
            }
            nodeIds[id] = Item(container, "MikiNodeId") ?? id.ToString("D");
            var attributes = Chunk(container, "Attributes");
            var pivot = Items(attributes).FirstOrDefault(item => Name(item) == "Bounds")
                ?? Items(attributes).FirstOrDefault(item => Name(item) == "Pivot");
            var anchor = Items(attributes).FirstOrDefault(item => Name(item) == "Pivot");
            var locked = Bool(Item(container, "Locked"));
            components.Add(new(id, type, Item(container, "Name") ?? Item(obj, "Name") ?? "", nickname, locked, X: Coordinate(pivot, "X"), Y: Coordinate(pivot, "Y"),
                Width: OptionalSize(pivot, "W"), Height: OptionalSize(pivot, "H"), PivotX: Coordinate(anchor, "X"), PivotY: Coordinate(anchor, "Y")));
            ports.Add((container, id));
            var portChunks = Chunks(container).Concat(Chunks(Chunk(container, "ParameterData")))
                .Where(node => Name(node) is "param_input" or "param_output" or "InputParam" or "OutputParam");
            foreach (var port in portChunks)
            {
                var portId = Id(Item(port, "InstanceGuid"));
                if (!owners.TryAdd(portId, id)) throw new FormatException();
                ports.Add((port, id));
            }
            var hasSources = Items(container).Any(item => Name(item) == "Source");
            if (type == SliderType)
            {
                var slider = Chunk(container, "Slider") ?? throw new FormatException();
                var accuracy = Int(Item(slider, "Interval") ?? "0") switch
                {
                    0 => GhSliderAccuracy.Float, 1 => GhSliderAccuracy.Integer,
                    2 => GhSliderAccuracy.Odd, 3 => GhSliderAccuracy.Even, _ => throw new FormatException()
                };
                var min = Number(Item(slider, "Min"));
                var max = Number(Item(slider, "Max"));
                var digits = Int(Item(slider, "Digits"));
                var current = Number(Item(slider, "Value"));
                if (min > max || digits is < 0 or > 12 || !Enum.IsDefined(accuracy) || current < min || current > max)
                    throw new FormatException();
                parameters.Add(new(id, nickname, GhParameterKind.Slider, JsonSerializer.SerializeToElement(current), min, max,
                    digits, locked, hasSources, !string.IsNullOrEmpty(Item(slider, "Expression")), accuracy));
            }
            else if (type == PanelType)
                parameters.Add(new(id, nickname, GhParameterKind.Panel, JsonSerializer.SerializeToElement(Item(container, "UserText") ?? ""),
                    Locked: locked, HasSources: hasSources));
            else if (type == ToggleType)
                parameters.Add(new(id, nickname, GhParameterKind.BooleanToggle, JsonSerializer.SerializeToElement(Bool(Item(container, "ToggleValue"), required: true)),
                    Locked: locked, HasSources: hasSources));
            // Runtime diagnostics are normally transient. Optional saved messages remain explicitly archived evidence.
            foreach (var message in Items(Chunk(container, "RuntimeMessages")))
                if (Name(message) is "Warning" or "Error")
                    diagnostics.Add(new(id, Name(message) == "Error" ? GhDiagnosticLevel.Error : GhDiagnosticLevel.Warning, message.Value, "archive"));
        }
        var wires = new List<GhWire>();
        foreach (var (port, owner) in ports)
        {
            var sources = Items(port).Where(item => Name(item) == "Source").ToArray();
            var count = Item(port, "SourceCount");
            if (count is not null && Int(count) != sources.Length) throw new FormatException();
            var modifier = TreeModifier(port);
            var targetId = Id(Item(port, "InstanceGuid"));
            var targetName = Item(port, "Name");
            foreach (var source in sources)
            {
                var sourceId = Id(source.Value);
                wires.Add(new(sourceId, targetId, owners.TryGetValue(sourceId, out var sourceOwner) ? sourceOwner : null, owner, modifier, targetName));
            }
        }
        var upstream = wires.Where(w => w.SourceComponentGuid.HasValue && nodeIds.ContainsKey(w.SourceComponentGuid.Value))
            .ToLookup(w => w.TargetComponentGuid, w => nodeIds[w.SourceComponentGuid!.Value]);
        var levels = diagnostics.ToLookup(d => d.InstanceGuid);
        for (var i = 0; i < components.Count; i++)
        {
            var c = components[i];
            var stage = groupMembership.GetValueOrDefault(c.InstanceGuid);
            var messages = levels[c.InstanceGuid];
            components[i] = c with
            {
                StageId = stage.Id, StageTitle = stage.Title,
                UpstreamNodeIds = new NodeIdList(upstream[c.InstanceGuid].Distinct().Order(StringComparer.Ordinal).ToArray()),
                Health = messages.Any(d => d.Level == GhDiagnosticLevel.Error) ? GhComponentHealth.Error :
                    messages.Any() ? GhComponentHealth.Warning : GhComponentHealth.Ok
            };
        }
        var documentId = Item(Chunk(definition, "DocumentHeader"), "DocumentID");
        return new(Item(Chunk(definition, "DefinitionProperties"), "Name") ?? "",
            components.OrderBy(item => item.InstanceGuid).ToArray(),
            wires.Distinct().OrderBy(item => item.TargetParameterGuid).ThenBy(item => item.SourceParameterGuid).ToArray(),
            parameters.OrderBy(item => item.InstanceGuid).ToArray(), diagnostics.ToArray(),
            documentId is null ? null : Id(documentId), Groups: groups.OrderBy(g => g.InstanceGuid).ToArray());
    }

    private static GhTreeModifier TreeModifier(XElement port)
    {
        var mapping = Item(port, "Flat") is { } flat ? (Bool(flat) ? 1 : 0) : Int(Item(port, "Mapping") ?? "0");
        return mapping switch
        {
            1 => GhTreeModifier.Flatten, 2 => GhTreeModifier.Graft,
            0 => Bool(Item(port, "SimplifyData")) ? GhTreeModifier.Simplify : GhTreeModifier.None,
            _ => throw new FormatException()
        };
    }

    // Parsed snapshots have value semantics, including their ordered upstream node identifiers.
    private sealed class NodeIdList(string[] values) : ReadOnlyCollection<string>(values)
    {
        public override bool Equals(object? obj) => obj is NodeIdList other && this.SequenceEqual(other);
        public override int GetHashCode()
        {
            var hash = new HashCode();
            foreach (var value in this) hash.Add(value, StringComparer.Ordinal);
            return hash.ToHashCode();
        }
    }
    private static double? Coordinate(XElement? pivot, string axis) => pivot is null ? null :
        double.TryParse(pivot.Element(axis)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
        && double.IsFinite(value) ? value : throw new FormatException();

    private static int? GroupArgb(XElement container)
    {
        var color = Items(container).FirstOrDefault(item => Name(item) == "Colour")?.Element("ARGB")?.Value;
        if (color is null) return null;
        var parts = color.Split(';');
        if (parts.Length != 4) throw new FormatException();
        var value = 0;
        foreach (var part in parts) value = value << 8 | byte.Parse(part, CultureInfo.InvariantCulture);
        return value;
    }

    private static double? OptionalSize(XElement? rect, string axis) => rect?.Element(axis) is null ? null : Coordinate(rect, axis);

    private static string? Name(XElement node) => (string?)node.Attribute("name");
    private static IEnumerable<XElement> Chunks(XElement? node) => node?.Element("chunks")?.Elements("chunk") ?? [];
    private static IEnumerable<XElement> Items(XElement? node) => node?.Element("items")?.Elements("item") ?? [];
    private static XElement? Chunk(XElement? node, string name)
    {
        var matches = Chunks(node).Where(child => Name(child) == name).Take(2).ToArray();
        return matches.Length > 1 ? throw new FormatException() : matches.FirstOrDefault();
    }
    private static string? Item(XElement? node, string name)
    {
        var matches = Items(node).Where(child => Name(child) == name).Take(2).ToArray();
        return matches.Length > 1 ? throw new FormatException() : matches.FirstOrDefault()?.Value;
    }
    private static Guid Id(string? value) => Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw new FormatException();
    private static int Int(string? value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : throw new FormatException();
    private static decimal Number(string? value) => decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : throw new FormatException();
    private static bool Bool(string? value, bool required = false) => value is null && !required ? false
        : bool.TryParse(value, out var result) ? result : throw new FormatException();
}
