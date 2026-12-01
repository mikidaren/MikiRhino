using System.Xml;
using System.Xml.Linq;

namespace MikiRhino.Plugin.Host;

internal static class GrasshopperGraphRevisionInput
{
    public static string PersistentXml(string xml)
    {
        using var text = new StringReader(xml);
        using var reader = XmlReader.Create(text, new XmlReaderSettings
        {
            XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 8 * 1024 * 1024
        });
        var root = XElement.Load(reader, LoadOptions.PreserveWhitespace);
        foreach (var items in root.Descendants("chunk").Where(c => (string?)c.Attribute("name") == "Attributes")
            .Select(c => c.Element("items")).OfType<XElement>())
        {
            items.Elements("item").Where(i => (string?)i.Attribute("name") == "Selected" &&
                (string?)i.Attribute("type_name") == "gh_bool").Remove();
            items.SetAttributeValue("count", items.Elements("item").Count());
        }
        // Canonicalize only archive-container indentation; retain whitespace inside item values.
        root.DescendantsAndSelf().Where(e => e.Name.LocalName is "chunk" or "chunks" or "items")
            .SelectMany(e => e.Nodes().OfType<XText>()).Where(n => string.IsNullOrWhiteSpace(n.Value)).Remove();
        return root.ToString(SaveOptions.DisableFormatting);
    }
}
