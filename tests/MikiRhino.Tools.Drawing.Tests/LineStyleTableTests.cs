using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Drawing.Engines;
using MikiRhino.Tools.Drawing.Localization;
using MikiRhino.Tools.Drawing.Models;

namespace MikiRhino.Tools.Drawing.Tests;

public sealed class LineStyleTableTests
{
    [Fact]
    public void EveryRoleHasDeterministicPositiveWidthAndDistinctLayer()
    {
        var styles = Enum.GetValues<LineWeightPreset>().Select(role => LineStyleTable.Resolve("Section A", role)).ToArray();
        Assert.All(styles, style =>
        {
            Assert.True(double.IsFinite(style.PrintWidthMillimeters) && style.PrintWidthMillimeters > 0);
            Assert.Equal($"Drawing::Section A::{style.Role}", style.LayerPath);
            Assert.Equal(style, LineStyleTable.Resolve("Section A", style.Role));
        });
        Assert.Equal(6, styles.Select(style => style.LayerPath).Distinct().Count());
        Assert.True(styles.Single(s => s.Role == LineWeightPreset.Cut).PrintWidthMillimeters > styles.Single(s => s.Role == LineWeightPreset.Visible).PrintWidthMillimeters);
        Assert.True(styles.Single(s => s.Role == LineWeightPreset.Visible).PrintWidthMillimeters > styles.Single(s => s.Role == LineWeightPreset.Hidden).PrintWidthMillimeters);
        Assert.Equal("Dashed", styles.Single(s => s.Role == LineWeightPreset.Hidden).LinetypeName);
        Assert.Equal("Center", styles.Single(s => s.Role == LineWeightPreset.Centerline).LinetypeName);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("A::B")]
    [InlineData("../A")]
    [InlineData("A\nB")]
    [InlineData("A ")]
    public void RejectsNamesThatCouldChangeLayerHierarchy(string name) =>
        Assert.Throws<InvalidOperationException>(() => LineStyleTable.Resolve(name, LineWeightPreset.Visible));

    [Fact]
    public void ExportAlwaysRequiresNonBypassableDestructiveApproval()
    {
        var descriptors = DrawingToolDefinitions.ForLocale();
        Assert.Equal(7, descriptors.Count);
        foreach (var (alias, original) in new[] { ("drawing_create_section", "drawing_create_section_cut"), ("drawing_create_layout", "drawing_compose_layout") })
        {
            var canonical = descriptors.Single(d => d.Name == original);
            Assert.Equal(canonical with { Name = alias }, descriptors.Single(d => d.Name == alias));
        }
        Assert.All(descriptors, descriptor => Assert.False(descriptor.ReadOnly));
        Assert.True(descriptors.Single(d => d.Name == "drawing_export_pdf").Destructive);
        Assert.All(descriptors.Where(d => d.Name is not ("drawing_export_pdf" or "drawing_add_dimensions")), descriptor => Assert.False(descriptor.Destructive));
        Assert.True(descriptors.Single(d => d.Name == "drawing_add_dimensions").Destructive);
        Assert.DoesNotContain("drawing.", DrawingToolDefinitions.ForLocale("zh-CN")[0].Description);
        Assert.NotEqual(DrawingI18n.Text("drawing.pdfFailed"), DrawingI18n.Text("drawing.pdfFailed", "zh-CN"));
    }

    [Theory]
    [InlineData("drawing_create_section_cut", "{\"name\":\"Plan\",\"plane\":\"xy\",\"direction\":\"positive\",\"elevationM\":1.2,\"widthM\":20,\"heightM\":30}", true)]
    [InlineData("drawing_create_section_cut", "{\"name\":\"Plan\",\"plane\":\"bad\",\"direction\":\"positive\",\"widthM\":20,\"heightM\":30}", false)]
    [InlineData("drawing_create_section_cut", "{\"name\":\"Plan\",\"plane\":\"xy\",\"direction\":\"positive\",\"widthM\":0,\"heightM\":30}", false)]
    [InlineData("drawing_compose_layout", "{\"layoutName\":\"A101\",\"viewNames\":[\"Plan\",\"Section\"],\"paperFormat\":\"A1\",\"orientation\":\"Landscape\",\"scaleDenominator\":100}", true)]
    [InlineData("drawing_compose_layout", "{\"layoutName\":\"A101\",\"viewNames\":[\"Plan\"],\"paperFormat\":\"A1\",\"orientation\":\"Landscape\"}", true)]
    [InlineData("drawing_compose_layout", "{\"layoutName\":\"A101\",\"viewNames\":[\"Plan\",\"Plan\"],\"paperFormat\":\"A1\",\"orientation\":\"Landscape\",\"scaleDenominator\":100}", false)]
    [InlineData("drawing_compose_layout", "{\"layoutName\":\"A101\",\"viewNames\":[\"Plan\"],\"paperFormat\":\"A1\",\"orientation\":\"Landscape\",\"scaleDenominator\":75}", false)]
    [InlineData("drawing_export_pdf", "{\"layoutIds\":[\"ca752235-d2de-40f7-8b64-79f360ca2824\"],\"path\":\"/tmp/drawing.pdf\",\"overwrite\":false}", true)]
    [InlineData("drawing_export_pdf", "{\"layoutIds\":[\"ca752235-d2de-40f7-8b64-79f360ca2824\",\"CA752235-D2DE-40F7-8B64-79F360CA2824\"],\"path\":\"/tmp/drawing.pdf\",\"overwrite\":true}", false)]
    [InlineData("drawing_export_pdf", "{\"layoutIds\":[\"ca752235-d2de-40f7-8b64-79f360ca2824\"],\"path\":\"/tmp/drawing.pdf\",\"overwrite\":false,\"overwrite\":true}", false)]
    public void ToolSchemasValidateTypedBoundedArguments(string tool, string json, bool valid)
    {
        using var args = JsonDocument.Parse(json);
        Assert.Equal(valid, ToolArgumentValidator.IsValid(args.RootElement, DrawingToolDefinitions.ForLocale().Single(t => t.Name == tool).Parameters));
    }
}
