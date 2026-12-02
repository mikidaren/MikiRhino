using System.Buffers.Binary;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MikiRhino.Host.Tests;

public sealed class ToolbarAssetTests
{
    private static readonly string[] Commands = ["! _MikiRhino"];
    private static readonly string[] IconNames = ["miki-panel"];
    private static readonly Lazy<Assembly> PluginAssembly = new(() => Assembly.Load(File.ReadAllBytes(AssetPath("MikiRhino.Plugin.rhp"))));

    [Fact]
    public void ToolbarContainsOnlyTheMainButtonWithEnglishAndChineseTooltips()
    {
        var root = ReadToolbar();
        Assert.Equal("5", (string?)root.Attribute("major_ver"));
        Assert.Equal("1033", (string?)root.Attribute("default_language_id"));
        var toolbar = Assert.Single(root.Element("tool_bars")!.Elements("tool_bar"));
        Assert.Equal("MikiRhino", toolbar.Element("text")!.Element("locale_1033")!.Value);
        var macros = root.Element("macros")!.Elements("macro_item").ToArray();
        Assert.Equal(Commands, macros.Select(macro => macro.Element("script")!.Value));
        Assert.Equal(new[] { "MikiRhino" },
            macros.Select(macro => macro.Element("button_text")!.Element("locale_1033")!.Value));
        Assert.Single(toolbar.Elements("tool_bar_item"));
        foreach (var developerButton in new[] { "MCP Start", "MCP Stop", "Self Test" })
            Assert.DoesNotContain(developerButton, root.ToString(), StringComparison.Ordinal);
        foreach (var macro in macros)
        {
            foreach (var field in new[] { "text", "tooltip", "button_text" })
            {
                Assert.False(string.IsNullOrWhiteSpace(macro.Element(field)?.Element("locale_1033")?.Value));
                Assert.False(string.IsNullOrWhiteSpace(macro.Element(field)?.Element("locale_2052")?.Value));
            }
        }
    }

    [Fact]
    public void ToolbarGroupIncludesRhino8DockingMetadata()
    {
        var group = Assert.Single(ReadToolbar().Element("tool_bar_groups")!.Elements("tool_bar_group"));
        Assert.Equal("3c5e8464-70ee-4929-b4c1-450f1df5acde", (string?)group.Attribute("guid"));
        Assert.Equal(Guid.Empty.ToString(), (string?)group.Attribute("dock_bar_guid32"));
        Assert.Equal("ff99462e-d3dd-4fa2-9d9f-23871f4a9e56", (string?)group.Attribute("active_tool_bar_group"));
        Assert.Equal("False", (string?)group.Attribute("single_file"));
        Assert.Equal("False", (string?)group.Attribute("hide_single_tab"));
        Assert.Equal("120,120", (string?)group.Attribute("point_floating"));

        var dockInfo = Assert.Single(group.Elements("dock_bar_info"));
        Assert.Equal("100", (string?)dockInfo.Attribute("dpi_scale"));
        Assert.Equal("False", (string?)dockInfo.Attribute("dock_bar"));
        Assert.Equal("True", (string?)dockInfo.Attribute("docking"));
        Assert.Equal("True", (string?)dockInfo.Attribute("horz"));
        Assert.Equal("True", (string?)dockInfo.Attribute("visible"));
        Assert.Equal("True", (string?)dockInfo.Attribute("floating"));
        Assert.Equal("8192", (string?)dockInfo.Attribute("mru_float_style"));
        Assert.Equal("59465", (string?)dockInfo.Attribute("bar_id"));
        Assert.Equal("32767", (string?)dockInfo.Attribute("mru_width"));
        Assert.Equal("-2,-2", (string?)dockInfo.Attribute("point_pos"));
        Assert.Equal("120,120", (string?)dockInfo.Attribute("float_point"));
        Assert.Equal("0,0,0,0", (string?)dockInfo.Attribute("rect_mru_dock_pos"));
        Assert.Equal("59419", (string?)dockInfo.Attribute("dock_location_u"));
        Assert.Equal("top", (string?)dockInfo.Attribute("dock_location"));
        Assert.Equal("220,56", (string?)dockInfo.Attribute("float_size"));
    }

    [Fact]
    public void IdentityGuidsAreUniqueAndAllTypedReferencesResolve()
    {
        var root = ReadToolbar();
        var identityNames = new HashSet<string> { "RhinoUI", "tool_bar_group", "tool_bar_group_item", "tool_bar", "tool_bar_item", "macro_item", "icon" };
        var definitions = root.DescendantsAndSelf().Where(element => identityNames.Contains(element.Name.LocalName)).ToArray();
        var group = Assert.Single(root.Element("tool_bar_groups")!.Elements("tool_bar_group"));
        Assert.True(Guid.TryParse((string?)group.Attribute("dock_bar_guid64"), out var dockBarId), "The 64-bit dock bar must have a valid GUID.");
        // The 32-bit zero sentinel and typed references are not new identity definitions.
        var ids = definitions.Select(Identity).Append(dockBarId).ToArray();
        Assert.All(ids, id => Assert.NotEqual(Guid.Empty, id));
        Assert.Equal(ids.Length, ids.Distinct().Count());
        var toolbar = Assert.Single(root.Element("tool_bars")!.Elements("tool_bar"));
        var groupItem = Assert.Single(group.Elements("tool_bar_group_item"));
        Assert.Equal(Identity(groupItem), Guid.Parse(group.Attribute("active_tool_bar_group")!.Value));
        Assert.Equal(Identity(toolbar), Guid.Parse(groupItem.Element("tool_bar_id")!.Value));
        var macros = root.Element("macros")!.Elements("macro_item").ToDictionary(Identity);
        var icons = root.Element("icons")!.Elements("icon").ToDictionary(Identity);
        Assert.Single(macros);
        Assert.Single(icons);
        var macroReferences = toolbar.Elements("tool_bar_item").Select(item => Guid.Parse(item.Element("left_macro_id")!.Value)).ToArray();
        Assert.Equal(macros.Keys.Order(), macroReferences.Order());
        var imageReferences = macros.Values.Select(macro => Guid.Parse(macro.Attribute("bitmap_id")!.Value)).ToArray();
        Assert.Equal(icons.Keys.Order(), imageReferences.Order());
        Assert.Contains(Guid.Parse(toolbar.Attribute("bitmap_id")!.Value), icons.Keys);
        Assert.Empty(toolbar.Elements("tool_bar_item").Elements("right_macro_id"));
    }

    [Fact]
    public void VectorIconsMatchTheActualPluginEmbeddedResources()
    {
        var icons = ReadToolbar().Element("icons")!.Elements("icon").ToArray();
        Assert.Equal(IconNames.Length, icons.Length);
        for (var index = 0; index < IconNames.Length; index++)
        {
            using var stream = Resource($"{IconNames[index]}.svg");
            var source = XDocument.Load(stream).Root!;
            var light = XDocument.Parse(icons[index].Element("light")!.Value).Root!;
            var dark = XDocument.Parse(icons[index].Element("dark")!.Value).Root!;
            Assert.True(XNode.DeepEquals(source, light), $"The RUI SVG differs from {IconNames[index]}.svg.");
            XNamespace ns = "http://www.w3.org/2000/svg";
            foreach (var (svg, fill, border, accent) in new[] { (light, "#F5F6FA", "#D2D6E0", "#0066CC"), (dark, "#1C1E24", "#3A3F4B", "#409CFF") })
            {
                var rect = Assert.Single(svg.Elements(ns + "rect"));
                Assert.Equal("11", (string?)rect.Attribute("rx"));
                Assert.Equal(fill, (string?)rect.Attribute("fill"));
                Assert.Equal(border, (string?)rect.Attribute("stroke"));
                var path = Assert.Single(svg.Elements(ns + "path"));
                Assert.Equal("M13 33V16L24 26L35 16V33", (string?)path.Attribute("d"));
                Assert.Equal(accent, (string?)path.Attribute("stroke"));
                Assert.Equal("3.4", (string?)path.Attribute("stroke-width"));
                Assert.Equal("round", (string?)path.Attribute("stroke-linecap"));
                Assert.Equal("round", (string?)path.Attribute("stroke-linejoin"));
            }
            foreach (var svg in new[] { light, dark })
            {
                Assert.Equal(XName.Get("svg", "http://www.w3.org/2000/svg"), svg.Name);
                Assert.Equal("0 0 48 48", (string?)svg.Attribute("viewBox"));
                Assert.NotEmpty(svg.Elements());
                Assert.DoesNotContain(svg.Descendants(), element => element.Name.LocalName is "image" or "script" or "foreignObject");
                Assert.DoesNotContain("@import", svg.ToString(), StringComparison.OrdinalIgnoreCase);
                foreach (var attribute in svg.DescendantsAndSelf().Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
                {
                    if (attribute.Name.LocalName == "href") Assert.StartsWith("#", attribute.Value);
                    Assert.False(Uri.TryCreate(attribute.Value, UriKind.Absolute, out _), "SVG assets must not reference external resources.");
                }
                foreach (Match url in Regex.Matches(svg.ToString(), """url\(\s*['"]?([^'"\)\s]+)""", RegexOptions.IgnoreCase))
                    Assert.StartsWith("#", url.Groups[1].Value);
            }
        }
    }

    [Fact]
    public void RasterFallbacksMapEveryLogicalIconToAValidPngSprite()
    {
        var root = ReadToolbar();
        var iconIds = root.Element("icons")!.Elements("icon").Select(Identity).Order().ToArray();
        var tables = root.Element("bitmaps")!.Elements().ToArray();
        Assert.Equal(new[] { "small_bitmap", "normal_bitmap", "large_bitmap" }, tables.Select(table => table.Name.LocalName));
        foreach (var (table, size) in tables.Zip(new[] { 16, 24, 32 }))
        {
            Assert.Equal(size, (int)table.Attribute("item_width")!);
            Assert.Equal(size, (int)table.Attribute("item_height")!);
            var entries = table.Elements("bitmap_item").ToArray();
            // Size variants share the SVG's logical image GUID, as in Rhino's native RUI format.
            Assert.Equal(iconIds, entries.Select(Identity).Order());
            Assert.Equal(new[] { 0 }, entries.Select(item => (int)item.Attribute("index")!).Order());
            var png = Convert.FromBase64String(table.Element("bitmap")!.Value);
            AssertPng(png, size * 250, size);
        }
    }

    [Fact]
    public void EmbeddedPanelIconContainsAllSupportedDisplaySizes()
    {
        using var stream = Resource("miki-panel.ico");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var bytes = copy.ToArray();
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)));
        var sizes = new[] { 16, 24, 32, 48, 64, 128, 256 };
        Assert.Equal(sizes.Length, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4)));
        for (var index = 0; index < sizes.Length; index++)
        {
            var entry = bytes.AsSpan(6 + index * 16, 16);
            Assert.Equal(sizes[index], entry[0] == 0 ? 256 : entry[0]);
            Assert.Equal(sizes[index], entry[1] == 0 ? 256 : entry[1]);
            var length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            Assert.InRange(offset, 6 + sizes.Length * 16, bytes.Length - 1);
            Assert.InRange(length, 24, bytes.Length - offset);
            AssertPng(bytes.AsSpan(offset, length), sizes[index], sizes[index]);
        }
    }

    private static void AssertPng(ReadOnlySpan<byte> bytes, int width, int height)
    {
        Assert.True(bytes.Length > 32);
        Assert.True(bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        Assert.True(bytes.Slice(12, 4).SequenceEqual("IHDR"u8));
        Assert.Equal(width, BinaryPrimitives.ReadInt32BigEndian(bytes[16..]));
        Assert.Equal(height, BinaryPrimitives.ReadInt32BigEndian(bytes[20..]));
    }

    private static Guid Identity(XElement element) => Guid.Parse(element.Attribute("guid")!.Value);
    private static XElement ReadToolbar() => XDocument.Load(AssetPath("MikiRhino.Plugin.rui")).Root!;
    private static string AssetPath(string name) => Path.Combine(AppContext.BaseDirectory, "PluginAssets", name);
    private static Stream Resource(string name) => PluginAssembly.Value.GetManifestResourceStream($"MikiRhino.Plugin.Resources.Icons.{name}")
        ?? throw new InvalidOperationException($"The built plug-in is missing embedded resource {name}.");
}
