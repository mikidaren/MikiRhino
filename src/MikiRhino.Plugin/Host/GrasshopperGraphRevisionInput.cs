using System.Xml;
using System.Xml.Linq;

namespace MikiRhino.Plugin.Host;

internal static class GrasshopperGraphRevisionInput
{
    public static string PersistentXml(string xml, bool ignoreLayout = false, bool ignoreNickname = false)
    {
        using var text = new StringReader(xml);
        using var reader = XmlReader.Create(text, new XmlReaderSettings
        {
            XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8 * 1024 * 1024
        });
        var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        if (ignoreNickname && root.Element("items") is { } top)
        {
            top.Elements("item").Where(i => (string?)i.Attribute("name") == "NickName").Remove();
            top.SetAttributeValue("count", top.Elements("item").Count());
        }
        foreach (var items in root.Descendants("chunk").Where(c => (string?)c.Attribute("name") == "Attributes")
            .Select(c => c.Element("items")).OfType<XElement>())
        {
            if (ignoreLayout && IsCanvasAttributes(root, items.Parent!))
                items.Elements("item").Where(i => (string?)i.Attribute("name") is "Pivot" or "Bounds").Remove();
            items.Elements("item").Where(i => (string?)i.Attribute("name") == "Selected" &&
                (string?)i.Attribute("type_name") == "gh_bool").Remove();
            items.SetAttributeValue("count", items.Elements("item").Count());
        }
        // Canonicalize only archive-container indentation; retain whitespace inside item values.
        root.DescendantsAndSelf().Where(e => e.Name.LocalName is "chunk" or "chunks" or "items")
            .SelectMany(e => e.Nodes().OfType<XText>()).Where(n => string.IsNullOrWhiteSpace(n.Value)).Remove();
        return root.ToString(SaveOptions.DisableFormatting);
    }
    private static bool IsCanvasAttributes(XElement root, XElement attributes)
    {
        var owner = attributes.Parent?.Parent;
        if (owner == root) return true;
        if ((string?)owner?.Attribute("name") is not ("param_input" or "param_output" or "InputParam" or "OutputParam")) return false;
        var parent = owner.Parent?.Parent;
        return parent == root || (string?)parent?.Attribute("name") == "ParameterData" && parent.Parent?.Parent == root;
    }

}
