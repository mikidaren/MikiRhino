using System.Xml.Linq;

namespace MikiRhino.Tools.Grasshopper.Engines;

internal sealed partial class GhxArchiveWriter
{
    // GH_PersistentParam.Read clears constructor defaults. Write the stock data just as GH writes it,
    // including on connected inputs so disconnecting a wire restores the normal parameter value.
    private static XElement Persistent(IEnumerable<XElement[]> values)
    {
        var items = values.Select((data, index) => Chunk("Item", data, index: index)).ToArray();
        return Chunk("PersistentData", [Item("Count", 1)],
            [Chunk("Branch", [Item("Count", items.Length), Item("Path", "{0}")], items, 0)]);
    }

    private static XElement[]? DefaultData(string component, string port) => (component, port) switch
    {
        ("Circle" or "Rectangle" or "Rotate", "Plane") => [Typed("plane", "plane", 72, new XElement[] {
            new("Ox",0), new("Oy",0), new("Oz",0), new("Xx",1), new("Xy",0), new("Xz",0), new("Yx",0), new("Yy",1), new("Yz",0) })],
        ("Contour", "Point") or ("Scale", "Center") => [Coordinate("Coordinate", 0)],
        ("Contour", "Direction") => [Coordinate("vector", 1)],
        ("Move", "Motion") => [Coordinate("vector", 10)],
        ("Range", "Domain") => [Domain(0, 1)],
        ("Rectangle", "X Size") => [Domain(-1, 1)],
        ("Rectangle", "Y Size") => [Domain(-2, 2)],
        ("ConstructPoint", _) or ("ConstructDomain", "Domain start") or ("Rectangle", "Radius") or ("Series", "Start") => [Item("number", 0d)],
        ("Circle", "Radius") or ("ConstructDomain", "Domain end") or ("Series", "Step") or ("UnitX" or "UnitY" or "UnitZ", "Factor") => [Item("number", 1d)],
        ("DivideCurve", "Count") or ("DivideSurface", "U Count" or "V Count") or ("Range", "Steps") or ("Series", "Count") => [Item("number", 10)],
        ("ListItem", "Index") => [Item("number", 0)],
        ("ListItem", "Wrap") => [Item("boolean", true)],
        ("DivideCurve", "Kinks") => [Item("boolean", false)],
        ("Scale", "Factor") => [Item("number", 0.5d)],
        ("Rotate", "Angle") => [Item("number", Math.PI / 2)],
        ("Loft", "Options") => [Item("Adjust", false), Item("Closed", false), Item("LoftEnds", 0), Item("LoftSimp", 0),
            Item("LoftType", 0), Item("Rebuild", 10), Item("Refit", 0.01d)],
        ("CustomPreview", "Material") => [Colour("diffuse", "255;221;160;221"), Colour("emission", "255;66;48;66"),
            Item("shine", 0.5d), Colour("specular", "255;255;255;255"), Item("transparency", 0d)],
        _ => null
    };
    private static XElement Domain(int a, int b) => Typed("Interval", "interval1d", 60, new XElement[] { new("A", a), new("B", b) });
    private static XElement Coordinate(string name, int z) => Typed(name, "point3d", 51, new XElement[] { new("X", 0), new("Y", 0), new("Z", z) });
}
