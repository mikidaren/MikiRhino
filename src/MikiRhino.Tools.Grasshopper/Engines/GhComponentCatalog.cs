using System.Collections.Frozen;

namespace MikiRhino.Tools.Grasshopper.Engines;

public enum GhPortAccess { Item, List, Tree }
public sealed record GhPortDefinition(string PortName, string ValueType, string? NickName = null,
    GhPortAccess Access = GhPortAccess.Item, bool Optional = false, Guid? ArchiveTypeId = null)
{
    public bool IsListByDefault => Access != GhPortAccess.Item;
}
public sealed record GhComponentDefinition(string CanonicalName, string Name, Guid TypeGuid, int Width, int Height,
    IReadOnlyList<GhPortDefinition> Inputs, IReadOnlyList<GhPortDefinition> Outputs, bool IsStandalone = false);

public sealed class GhComponentCatalog
{
    public static readonly Guid GroupType = new("c552a431-af5b-46a9-a8a4-0fcbc27ef596");
    public static GhComponentCatalog Standard { get; } = new();
    public IReadOnlyDictionary<string, GhComponentDefinition> Components { get; }

    // Only the host can extend the catalog. A recipe can never introduce or override a component GUID.
    public GhComponentCatalog(IEnumerable<GhComponentDefinition>? additional = null)
    {
        var definitions = BuiltIns().Concat(additional ?? []).ToArray();
        if (definitions.Any(d => d.TypeGuid == Guid.Empty || d.Width <= 0 || d.Height <= 0)
            || definitions.Select(d => d.TypeGuid).Distinct().Count() != definitions.Length)
            throw new ArgumentException(nameof(additional));
        Components = definitions.ToFrozenDictionary(d => d.CanonicalName, StringComparer.Ordinal);
    }

    // GUIDs and native port order/access were read from McNeel SDK types and Grasshopper's native sample archives.
    // Standalone IGH_Param objects have no child ports. Their recipe names address the parameter itself.
    private static GhComponentDefinition[] BuiltIns() =>
    [
        new("Area", "Area", new("2e205f24-9279-47b2-b414-d06dcd0b21a7"), 148, 44,
            [new("Geometry", "Geometry", NickName: "Geometry")],
            [new("Area", "Number", NickName: "Area"), new("Centroid", "Point", NickName: "Centroid")]),
        new("BooleanToggle", "Boolean Toggle", new("2e78987b-9dfb-42a2-8b76-3923ac8bd91a"), 148, 28,
            [],
            [new("Value", "Boolean")], IsStandalone: true),
        new("BoundarySurfaces", "Boundary Surfaces", new("d51e9b65-aa4e-4fd6-976c-cef35d421d05"), 148, 40,
            [new("Edges", "Curve", NickName: "Edges", Access: GhPortAccess.List)],
            [new("Surfaces", "Brep", NickName: "Surfaces", Access: GhPortAccess.List)]),
        new("BrepJoin", "Brep Join", new("1addcc85-b04e-46e6-bd4a-6f6c93bf7efd"), 148, 44,
            [new("Breps", "Brep", NickName: "Breps", Access: GhPortAccess.List)],
            [new("Breps", "Brep", NickName: "Breps", Access: GhPortAccess.List), new("Closed", "Boolean", NickName: "Closed", Access: GhPortAccess.List)]),
        new("BrepParam", "Brep", new("919e146f-30ae-4aae-be34-4d72f555e7da"), 150, 60,
            [new("Brep", "Brep")],
            [new("Brep", "Brep")], IsStandalone: true),
        new("Circle", "Circle", new("807b86e3-be8d-4970-92b5-f8cdcb45b06b"), 148, 77,
            [new("Plane", "Plane", NickName: "P"), new("Radius", "Number", NickName: "R")],
            [new("Circle", "Circle", NickName: "C")]),
        new("ConstructDomain", "Construct Domain", new("d1a28e95-cf96-4936-bf34-8bf142d731bf"), 152, 44,
            [new("Domain start", "Number", NickName: "Domain start"), new("Domain end", "Number", NickName: "Domain end")],
            [new("Domain", "Domain", NickName: "Domain")]),
        new("ConstructPoint", "Construct Point", new("3581f42a-9592-4549-bd6b-1c0fc39d067b"), 148, 64,
            [new("X coordinate", "Number", NickName: "X"), new("Y coordinate", "Number", NickName: "Y"), new("Z coordinate", "Number", NickName: "Z")],
            [new("Point", "Point", NickName: "Pt")]),
        new("Contour", "Contour", new("3b112fb6-3eba-42d2-ba75-0f903c18faab"), 148, 84,
            [new("Shape", "Geometry", NickName: "Shape"), new("Point", "Point", NickName: "Point"), new("Direction", "Vector", NickName: "Direction"), new("Distance", "Number", NickName: "Distance")],
            [new("Contours", "Curve", NickName: "Contours", Access: GhPortAccess.Tree)]),
        new("CurveParam", "Curve", new("d5967b9f-e8ee-436b-a8ad-29fdcecf32d5"), 150, 60,
            [new("Curve", "Curve")],
            [new("Curve", "Curve")], IsStandalone: true),
        new("CustomPreview", "Custom Preview", new("537b0419-bbc2-4ff4-bf08-afe526367b2c"), 148, 44,
            [new("Geometry", "Geometry", NickName: "G"), new("Material", "Material", NickName: "M")],
            []),
        new("DeconstructBrep", "Deconstruct Brep", new("8d372bdc-9800-45e9-8a26-6e33c5253e21"), 148, 64,
            [new("Brep", "Brep", NickName: "Brep")],
            [new("Faces", "Surface", NickName: "Faces", Access: GhPortAccess.List), new("Edges", "Curve", NickName: "Edges", Access: GhPortAccess.List), new("Vertices", "Point", NickName: "Vertices", Access: GhPortAccess.List)]),
        new("DivideCurve", "Divide Curve", new("2162e72e-72fc-4bf8-9459-d4d82fa8aa14"), 148, 64,
            [new("Curve", "Curve", NickName: "C"), new("Count", "Integer", NickName: "N"), new("Kinks", "Boolean", NickName: "K")],
            [new("Points", "Point", NickName: "P", Access: GhPortAccess.List), new("Tangents", "Vector", NickName: "T", Access: GhPortAccess.List), new("Parameters", "Number", NickName: "t", Access: GhPortAccess.List)]),
        new("DivideSurface", "Divide Surface", new("5106bafc-d5d4-4983-83e7-7be3ed07f502"), 161, 64,
            [new("Surface", "Surface", NickName: "Surface"), new("U Count", "Integer", NickName: "U Count"), new("V Count", "Integer", NickName: "V Count")],
            [new("Points", "Point", NickName: "Points", Access: GhPortAccess.Tree), new("Normals", "Vector", NickName: "Normals", Access: GhPortAccess.Tree), new("Parameters", "Point", NickName: "Parameters", Access: GhPortAccess.Tree)]),
        new("Extrude", "Extrude", new("962034e9-cc27-4394-afc4-5c16e3447cf9"), 148, 44,
            [new("Base", "Geometry", NickName: "Base"), new("Direction", "Vector", NickName: "Direction")],
            [new("Extrusion", "Surface", NickName: "Extrusion")]),
        new("GeometryPipeline", "Geometry Pipeline", new("b341e2e5-c4b3-49a3-b3a4-b4e6e2054516"), 220, 90,
            [],
            [new("Geometry", "Geometry")], IsStandalone: true),
        new("ListItem", "List Item", new("59daf374-bc21-4a5e-8282-5504fb7ae9ae"), 148, 64,
            [new("List", "Data", NickName: "L", Access: GhPortAccess.List, ArchiveTypeId: new Guid("8ec86459-bf01-4409-baee-174d0d2b13d0")), new("Index", "Integer", NickName: "i", ArchiveTypeId: new Guid("2e3ab970-8545-46bb-836c-1c11e5610bce")), new("Wrap", "Boolean", NickName: "W", ArchiveTypeId: new Guid("cb95db89-6165-43b6-9c41-5702bc5bf137"))],
            [new("Item", "Data", NickName: "i", ArchiveTypeId: new Guid("8ec86459-bf01-4409-baee-174d0d2b13d0"))]),
        new("Loft", "Loft", new("a7a41d0a-2188-4f7a-82cc-1a2c4e4ec850"), 148, 44,
            [new("Curves", "Curve", NickName: "Curves", Access: GhPortAccess.List), new("Options", "LoftOptions", NickName: "Options")],
            [new("Loft", "Brep", NickName: "Loft")]),
        new("Merge", "Merge", new("3cadddef-1e2b-4c09-9390-0e8f78f7609f"), 148, 64,
            [new("Data 1", "Data", NickName: "D1", Access: GhPortAccess.Tree, Optional: true, ArchiveTypeId: new Guid("8ec86459-bf01-4409-baee-174d0d2b13d0")), new("Data 2", "Data", NickName: "D2", Access: GhPortAccess.Tree, Optional: true, ArchiveTypeId: new Guid("8ec86459-bf01-4409-baee-174d0d2b13d0"))],
            [new("Result", "Data", NickName: "R", Access: GhPortAccess.Tree, ArchiveTypeId: new Guid("8ec86459-bf01-4409-baee-174d0d2b13d0"))]),
        new("Move", "Move", new("e9eb1dcf-92f6-4d4d-84ae-96222d60f56b"), 148, 44,
            [new("Geometry", "Geometry", NickName: "G", Optional: true), new("Motion", "Vector", NickName: "T")],
            [new("Geometry", "Geometry", NickName: "G"), new("Transform", "Transform", NickName: "X")]),
        new("NumberSlider", "Number Slider", new("57da07bd-ecab-415d-9d86-af36d7073abc"), 220, 28,
            [],
            [new("Value", "Number")], IsStandalone: true),
        new("Panel", "Panel", new("59e0b89a-e487-49f8-bab8-b5bab16be14c"), 150, 60,
            [new("Text", "Text")],
            [new("Text", "Text")], IsStandalone: true),
        new("Python3Script", "Python 3 Script", new("719467e6-7cf5-4848-99b0-c5dd57e5442c"), 148, 44,
            [new("x", "Data", NickName: "x", Optional: true, ArchiveTypeId: new Guid("08908df5-fa14-4982-9ab2-1aa0927566aa")), new("y", "Data", NickName: "y", Optional: true, ArchiveTypeId: new Guid("08908df5-fa14-4982-9ab2-1aa0927566aa"))],
            [new("out", "Text", NickName: "out", ArchiveTypeId: new Guid("3ede854e-c753-40eb-84cb-b48008f14fd4")), new("a", "Data", NickName: "a", ArchiveTypeId: new Guid("08908df5-fa14-4982-9ab2-1aa0927566aa"))]),
        new("Range", "Range", new("9445ca40-cc73-4861-a455-146308676855"), 148, 44,
            [new("Domain", "Domain", NickName: "Domain"), new("Steps", "Integer", NickName: "Steps")],
            [new("Range", "Number", NickName: "Range", Access: GhPortAccess.List)]),
        new("Rectangle", "Rectangle", new("d93100b6-d50b-40b2-831a-814659dc38e3"), 148, 84,
            [new("Plane", "Plane", NickName: "Plane"), new("X Size", "Domain", NickName: "X Size"), new("Y Size", "Domain", NickName: "Y Size"), new("Radius", "Number", NickName: "Radius")],
            [new("Rectangle", "Rectangle", NickName: "Rectangle"), new("Length", "Number", NickName: "Length")]),
        new("Rotate", "Rotate", new("b7798b74-037e-4f0c-8ac7-dc1043d093e0"), 148, 64,
            [new("Geometry", "Geometry", NickName: "G", Optional: true), new("Angle", "Number", NickName: "A"), new("Plane", "Plane", NickName: "P")],
            [new("Geometry", "Geometry", NickName: "G"), new("Transform", "Transform", NickName: "X")]),
        new("Scale", "Scale", new("4d2a06bd-4b0f-4c65-9ee0-4220e4c01703"), 148, 64,
            [new("Geometry", "Geometry", NickName: "Geometry", Optional: true), new("Center", "Point", NickName: "Center"), new("Factor", "Number", NickName: "Factor")],
            [new("Geometry", "Geometry", NickName: "Geometry"), new("Transform", "Transform", NickName: "Transform")]),
        new("Series", "Series", new("e64c5fb1-845c-4ab1-8911-5f338516ba67"), 148, 64,
            [new("Start", "Number", NickName: "S"), new("Step", "Number", NickName: "N"), new("Count", "Integer", NickName: "C")],
            [new("Series", "Number", NickName: "S", Access: GhPortAccess.List)]),
        new("UnitX", "Unit X", new("79f9fbb3-8f1d-4d9a-88a9-f7961b1012cd"), 148, 40,
            [new("Factor", "Number", NickName: "F")],
            [new("Unit vector", "Vector", NickName: "V")]),
        new("UnitY", "Unit Y", new("d3d195ea-2d59-4ffa-90b1-8b7ff3369f69"), 148, 40,
            [new("Factor", "Number", NickName: "F")],
            [new("Unit vector", "Vector", NickName: "V")]),
        new("UnitZ", "Unit Z", new("9103c240-a6a9-4223-9b42-dbd19bf38e2b"), 148, 40,
            [new("Factor", "Number", NickName: "F")],
            [new("Unit vector", "Vector", NickName: "V")]),
        new("Volume", "Volume", new("224f7648-5956-4b26-80d9-8d771f3dfd5d"), 148, 44,
            [new("Geometry", "Geometry", NickName: "G")],
            [new("Volume", "Number", NickName: "V"), new("Centroid", "Point", NickName: "C")]),
    ];
}
