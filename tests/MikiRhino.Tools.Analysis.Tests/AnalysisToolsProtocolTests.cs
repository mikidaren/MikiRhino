using System.Text.Json;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Loading;
using MikiRhino.Tools.Analysis.Localization;

namespace MikiRhino.Tools.Analysis.Tests;

public sealed class AnalysisToolsProtocolTests
{
    [Fact]
    public void AdvertisedArrayCapWorksAtNativeAndMcpValidatorBoundary()
    {
        var descriptors = AnalysisToolDefinitions.ForLocale();
        var view = descriptors.Single(d=>d.Name=="analysis_view_quality");
        Assert.True(view.ReadOnly); Assert.True(descriptors.Single(d=>d.Name=="analysis_solar_hours").ReadOnly);
        Assert.False(descriptors.Single(d=>d.Name=="parametric_goal_seek").ReadOnly);
        var axis = new { x=0,y=0,z=1 };
        var samples = Enumerable.Range(0,2501).Select(i=> new {id=i.ToString(),position=axis,normal=axis}).ToArray();
        Assert.True(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new {samplePoints=samples[..2500],rayCount=64}),view.Parameters));
        Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new {samplePoints=samples}),view.Parameters));
        Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(new {samplePoints=samples[..1],rayCount=65}),view.Parameters));
        var goal = descriptors.Single(d=>d.Name=="parametric_goal_seek").Parameters;
        var r = new {targetId="123",parameters=new[]{ new{name="Width",min=1,max=10,step=0.1} },constraints=new[]{new {metricName="GFA_m2",minValue=300d}},maxEvaluations=65};
        Assert.False(ToolArgumentValidator.IsValid(JsonSerializer.SerializeToElement(r),goal));
    }

    [Fact]
    public void DescriptionsDiagnosticsAndActualSkillHaveBothLocales()
    {
        foreach (var key in AnalysisI18n.Keys)
        {
            var en = AnalysisI18n.Text(key,"en",1,2); var zh = AnalysisI18n.Text(key,"zh-CN",1,2);
            Assert.NotEqual(en,zh); Assert.False(string.IsNullOrWhiteSpace(en)); Assert.Contains(zh,c=>c>127);
        }
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!Directory.Exists(Path.Combine(directory.FullName,"skills","builtin"))) directory = directory.Parent!;
        var loaded = new SkillLoader().Load(Path.Combine(directory.FullName,"skills","builtin"));
        Assert.Empty(loaded.Errors);
        var skill = Assert.Single(loaded.Skills, s=>s.SlashCommand=="/analyze");
        Assert.False(skill.ReadOnly);
        foreach(var descriptor in AnalysisToolDefinitions.ForLocale()) Assert.Contains(descriptor.Name,skill.BodyMarkdown);
        Assert.Contains("PreviewHeightM",skill.BodyMarkdown);
    }
}
