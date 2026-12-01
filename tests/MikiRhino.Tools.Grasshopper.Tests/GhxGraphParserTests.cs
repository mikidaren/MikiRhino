using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;
using MikiRhino.Tools.Grasshopper.Serialization;
using System.Text.Json;
using System.Xml.Linq;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GhxGraphParserTests
{
    [Fact]
    public void ManySourcesShareTheirSocketIdentityAndNameAndRejectDuplicateTargetFields()
    {
        var doc = XDocument.Parse(GhTestData.Xml());
        var port = doc.Descendants("chunk").First(c => (string?)c.Attribute("name") == "param_input").Element("items")!;
        XElement Item(string name) => port.Elements("item").Single(i => (string?)i.Attribute("name") == name);
        var target = Guid.Parse(Item("InstanceGuid").Value); var template = Item("Source");
        for (var i = 1; i < 1024; i++)
        {
            var source = new XElement(template) { Value = Guid.NewGuid().ToString() };
            source.SetAttributeValue("index", i); port.Add(source);
        }
        Item("SourceCount").Value = "1024"; port.SetAttributeValue("count", port.Elements().Count());
        var wires = new GhxGraphParser().Parse(doc.ToString()).Wires.Where(w => w.TargetParameterGuid == target).ToArray();
        var targetName = Item("Name").Value;
        Assert.Equal(1024, wires.Length); Assert.All(wires, w => Assert.Equal(targetName, w.TargetPortName));
        foreach (var name in new[] { "Name", "InstanceGuid" })
        {
            var duplicate = new XElement(Item(name)); port.Add(duplicate); port.SetAttributeValue("count", port.Elements().Count());
            Assert.Equal("gh.invalidArchive", Assert.Throws<InvalidOperationException>(() => new GhxGraphParser().Parse(doc.ToString())).Data["i18nKey"]);
            duplicate.Remove();
        }
    }

    [Fact]
    public void ReadsRealGhIoContainersPortsControlsAndArchivedDiagnostics()
    {
        var graph = GhTestData.Graph();
        Assert.Equal("Sample Pavilion", graph.DocumentName);
        Assert.Equal(Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd"), graph.DocumentId);
        Assert.Null(graph.RuntimeId);
        Assert.False(graph.RuntimeDiagnosticsAvailable);
        Assert.Equal(6, graph.Components.Count);
        Assert.Equal(5, graph.Parameters.Count);
        var slider = graph.Parameters.Single(item => item.NickName == "Span");
        Assert.Equal(GhxGraphParser.SliderType, graph.Components.Single(item => item.InstanceGuid == slider.InstanceGuid).TypeGuid);
        Assert.NotEqual(GhxGraphParser.SliderType, slider.InstanceGuid);
        Assert.Equal(1m, slider.Min);
        Assert.Equal(30m, slider.Max);
        Assert.Equal(2, slider.Decimals);
        Assert.Equal(12.5m, slider.CurrentValue.GetDecimal());
        Assert.Equal("Timber pavilion\n入口", graph.Parameters.Single(item => item.NickName == "Label").CurrentValue.GetString());
        Assert.True(graph.Parameters.Single(item => item.NickName == "Enabled").CurrentValue.GetBoolean());
        Assert.True(graph.Parameters.Single(item => item.NickName == "Result").HasSources);
        Assert.Equal(3, graph.Wires.Count);
        var wire = graph.Wires.Single(item => item.TargetComponentGuid == Guid.Parse("66666666-6666-4666-8666-666666666666"));
        Assert.Equal(Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbb1"), wire.SourceParameterGuid);
        Assert.Equal(Guid.Parse("55555555-5555-4555-8555-555555555555"), wire.SourceComponentGuid);
        Assert.Collection(graph.Diagnostics,
            item => { Assert.Equal(GhDiagnosticLevel.Warning, item.Level); Assert.Contains("span", item.Message); },
            item => { Assert.Equal(GhDiagnosticLevel.Error, item.Level); Assert.Contains("structural", item.Message); });
        Assert.All(graph.Diagnostics, item => Assert.Equal("archive", item.Origin));
    }

    [Theory]
    [InlineData("<Archive>")]
    [InlineData("<Archive />")]
    [InlineData("<!DOCTYPE Archive [<!ENTITY xxe SYSTEM 'file:///etc/passwd'>]><Archive>&xxe;</Archive>")]
    [InlineData("<!DOCTYPE Archive [<!ENTITY x 'a'><!ENTITY y '&x;&x;'>]><Archive>&y;</Archive>")]
    [InlineData("<Archive xmlns='https://untrusted.example'><chunks /></Archive>")]
    public void RejectsMalformedOrEntityEnabledXml(string xml) =>
        Assert.Equal("gh.invalidArchive", Assert.Throws<InvalidOperationException>(() => new GhxGraphParser().Parse(xml)).Data["i18nKey"]);

    [Fact]
    public void RejectsDuplicateInstancesInvalidNumbersAndWrongSourceCounts()
    {
        var xml = GhTestData.Xml();
        var invalid = new[]
        {
            xml.Replace("22222222-2222-4222-8222-222222222222", GhTestData.SpanId.ToString(), StringComparison.Ordinal),
            xml.Replace(">12.5<", ">NaN<", StringComparison.Ordinal),
            xml.Replace("name=\"SourceCount\" type_name=\"gh_int32\" type_code=\"3\">1<", "name=\"SourceCount\" type_name=\"gh_int32\" type_code=\"3\">2<", StringComparison.Ordinal)
        };
        Assert.All(invalid, value => Assert.Equal("gh.invalidArchive", Assert.Throws<InvalidOperationException>(
            () => new GhxGraphParser().Parse(value)).Data["i18nKey"]));
    }

    [Fact]
    public void EnforcesSizeAndDepthBeforeBuildingTheXmlTree()
    {
        Assert.Equal("gh.archiveTooLarge", Assert.Throws<InvalidOperationException>(() =>
            new GhxGraphParser().Parse(new string('x', GhxGraphParser.MaximumCharacters + 1))).Data["i18nKey"]);
        var deep = "<Archive>" + string.Concat(Enumerable.Repeat("<chunk>", 65)) + string.Concat(Enumerable.Repeat("</chunk>", 65)) + "</Archive>";
        Assert.Equal("gh.archiveTooLarge", Assert.Throws<InvalidOperationException>(() => new GhxGraphParser().Parse(deep)).Data["i18nKey"]);
    }

    [Theory]
    [InlineData(2, GhSliderAccuracy.Odd)]
    [InlineData(3, GhSliderAccuracy.Even)]
    public void UsesArchiveIntervalMappingRatherThanTheDifferentSdkEnumValues(int interval, GhSliderAccuracy accuracy)
    {
        var xml = GhTestData.Xml().Replace("name=\"Interval\" type_name=\"gh_int32\" type_code=\"3\">0<",
            $"name=\"Interval\" type_name=\"gh_int32\" type_code=\"3\">{interval}<", StringComparison.Ordinal);
        Assert.All(new GhxGraphParser().Parse(xml).Parameters.Where(item => item.Kind == GhParameterKind.Slider), item => Assert.Equal(accuracy, item.Accuracy));
    }

    [Fact]
    public void FileInspectionIsDeterministicAndDoesNotReferenceCadAssemblies()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample-pavilion.ghx");
        var parser = new GhxGraphParser();
        var first = parser.ParseFile(path);
        var second = parser.ParseFile(path);
        Assert.Equal(Path.GetFullPath(path), first.DefinitionPath);
        Assert.Equal(first.Components, second.Components);
        Assert.Equal(first.Wires, second.Wires);
        Assert.DoesNotContain(typeof(GhxGraphParser).Assembly.GetReferencedAssemblies(), reference =>
            reference.Name is "RhinoCommon" or "Grasshopper" or "GH_IO" or "Eto" or "WindowsBase");
        Assert.Equal("gh.fileUnavailable", Assert.Throws<InvalidOperationException>(() => parser.ParseFile("file.gh")).Data["i18nKey"]);
    }

    [Fact]
    public void LocalizesParserFailuresWithoutReturningFileContents()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new GhxGraphParser().Parse("<secret>private</secret>", "zh-CN"));
        Assert.Contains("存档", error.Message);
        Assert.DoesNotContain("private", error.Message);
    }

    [Fact]
    public void RejectsInvalidUtf8InsteadOfReplacingArchiveText()
    {
        var path = Path.Combine(Path.GetTempPath(), "miki-gh-invalid-" + Guid.NewGuid().ToString("N") + ".ghx");
        try
        {
            File.WriteAllBytes(path, [0xff, 0xff, 0x61]);
            Assert.Equal("gh.invalidArchive", Assert.Throws<InvalidOperationException>(() => new GhxGraphParser().ParseFile(path)).Data["i18nKey"]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void OutputBudgetRejectsLargeIndividualAndCombinedTextWithoutTruncation()
    {
        var budget = new GhOutputBudget();
        Assert.Equal("exact text", budget.Text("exact text", 20));
        Assert.Equal("gh.graphTooLarge", Assert.Throws<InvalidOperationException>(() => budget.Text(new string('x', 257), 256)).Data["i18nKey"]);
        budget = new GhOutputBudget();
        for (var index = 0; index < 16; index++) budget.Text(new string('x', 65536), 65536);
        Assert.Throws<InvalidOperationException>(() => budget.Text("x", 1));
        Assert.Throws<InvalidOperationException>(() => GhOutputBudget.Serialize(new { text = new string('x', GhOutputBudget.MaximumOutputBytes) }, new JsonSerializerOptions()));
    }
}

internal static class GhTestData
{
    public static readonly Guid SpanId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    public static string Xml() => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sample-pavilion.ghx"));
    public static GhGraphSnapshot Graph() => new GhxGraphParser().Parse(Xml());
}
