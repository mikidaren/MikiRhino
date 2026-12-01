using System.Text.Json;
using System.Xml.Linq;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Skills.Tests;

public sealed class ExampleSkillsValidationTests
{
    [Fact]
    public void LoadsThreeCopyReadyExamplesWithCorrectExecutionAndLicenseBoundaries()
    {
        var result = new SkillLoader().Load(ExamplesRoot());
        Assert.Empty(result.Errors);
        Assert.Equal(new[] { "daylight-courtyard-check", "facade-louvers", "pavilion-canopy" },
            result.Skills.Select(skill => skill.Id).Order(StringComparer.Ordinal));
        Assert.Collection(result.Skills,
            skill => { Assert.Equal("/daylight-courtyard", skill.SlashCommand); Assert.Equal(SkillExecutionMode.Prompt, skill.ExecutionMode); Assert.True(skill.ReadOnly); Assert.Null(skill.EntryScript); },
            skill => { Assert.Equal("/facade-louvers", skill.SlashCommand); Assert.Equal(SkillExecutionMode.Python, skill.ExecutionMode); Assert.False(skill.ReadOnly); Assert.Equal("scripts/generate_louvers.py", skill.EntryScript); },
            skill => { Assert.Equal("/pavilion-canopy", skill.SlashCommand); Assert.Equal(SkillExecutionMode.Grasshopper, skill.ExecutionMode); Assert.False(skill.ReadOnly); Assert.Equal("pavilion-canopy.ghx", skill.EntryScript); });
        Assert.All(result.Skills, skill =>
        {
            Assert.Empty(new SkillValidator().Validate(skill).Errors);
            Assert.Equal(new[] { "8", "9" }, skill.RhinoVersions);
            Assert.False(string.IsNullOrWhiteSpace(skill.NameZh));
            Assert.False(string.IsNullOrWhiteSpace(skill.DescriptionZh));
            Assert.Contains("License: MIT", skill.BodyMarkdown);
            var license = File.ReadAllText(Path.Combine(skill.RootDirectory, "LICENSE"));
            Assert.Contains("MIT License", license);
            Assert.Contains("Permission is hereby granted, free of charge", license);
            Assert.Contains("THE SOFTWARE IS PROVIDED", license);
            if (skill.ResolvedEntryScriptPath is { } path)
            {
                Assert.True(File.Exists(path));
                Assert.StartsWith(skill.RootDirectory + Path.DirectorySeparatorChar, path, StringComparison.Ordinal);
                Assert.Null(new FileInfo(path).LinkTarget);
                Assert.False(new SkillValidator().Validate(skill with { EntryScript = "../outside.py" }).IsValid);
            }
        });
    }

    [Fact]
    public void PythonEntryUsesExplicitBindingsAndPassesTheRealDispatchFileBoundary()
    {
        var skill = Example("facade-louvers");
        var dispatch = new PythonSkillDispatch(skill.RootDirectory, skill.EntryScript!, skill.ResolvedEntryScriptPath!, skill.ReadOnly);
        var source = dispatch.ReadScript();
        Assert.Contains("__rhino_doc__", source);
        Assert.Contains("__miki_args__", source);
        Assert.DoesNotContain("scriptcontext", source, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(@"\b(?:rhinoscriptsyntax|RhinoDoc|ActiveDoc|RunScript|BeginUndoRecord|EndUndoRecord|UndoRecordingEnabled|Undo|Redo)\b|__miki_(?!args__\b)", source);
        var descriptor = dispatch.ToToolDescriptor("skill_facade_louvers", skill.Description, skill.Parameters);
        Assert.False(descriptor.ReadOnly);
        Assert.True(descriptor.Destructive);
        Assert.Equal(new[] { "bayWidthM", "bayHeightM", "louverCount", "finDepthM", "layerName" },
            skill.Parameters.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
    }

    [Fact]
    public void CanopyIsAWiredConstructionGraphWithEverySliderReachingTheRibOutput()
    {
        var (_, graph) = Canopy();
        Assert.Null(graph.RuntimeId);
        Assert.False(graph.RuntimeDiagnosticsAvailable);
        Assert.Equal(10, graph.Components.Count);
        Assert.Equal(3, graph.Parameters.Count);
        Assert.Equal(9, graph.Wires.Count);
        Assert.All(graph.Wires, wire => Assert.NotNull(wire.SourceComponentGuid));
        var output = Assert.Single(graph.Components, component => component.NickName == "Canopy ribs");
        Assert.Equal(Guid.Parse("e9eb1dcf-92f6-4d4d-84ae-96222d60f56b"), output.TypeGuid);
        Assert.Contains(graph.Components, component => component.TypeGuid == Guid.Parse("2a43ef96-8f87-4892-8b94-237a47e8d3cf"));
        Assert.Contains(graph.Components, component => component.TypeGuid == Guid.Parse("e64c5fb1-845c-4ab1-8911-5f338516ba67"));
        Assert.All(graph.Parameters, parameter =>
        {
            var visited = new HashSet<Guid> { parameter.InstanceGuid };
            var queue = new Queue<Guid>(visited);
            while (queue.TryDequeue(out var id))
                foreach (var wire in graph.Wires.Where(wire => wire.SourceComponentGuid == id))
                    if (visited.Add(wire.TargetComponentGuid)) queue.Enqueue(wire.TargetComponentGuid);
            Assert.Contains(output.InstanceGuid, visited);
        });
        var xml = XDocument.Load(Example("pavilion-canopy").ResolvedEntryScriptPath!);
        var properties = Assert.Single(xml.Descendants("chunk"), node => (string?)node.Attribute("name") == "DefinitionProperties");
        var projection = Assert.Single(properties.Descendants("chunk"), node => (string?)node.Attribute("name") == "Projection");
        Assert.Contains(projection.Descendants("item"), node => (string?)node.Attribute("name") == "Target");
        Assert.Contains(projection.Descendants("item"), node => (string?)node.Attribute("name") == "Zoom");
        foreach (var collection in xml.Descendants().Where(node => node.Name == "items" || node.Name == "chunks"))
            Assert.Equal(collection.Elements().Count(), (int)collection.Attribute("count")!);
    }

    [Theory]
    [InlineData(6, 3, 7)]
    [InlineData(2, 2, 2)]
    [InlineData(20, 8, 32)]
    public void BindsSampleAndBoundaryArgumentsToExactlyTheDeclaredSliders(decimal span, decimal height, int ribs)
    {
        var (skill, archive) = Canopy();
        // The archive has no live runtime. Supply a test association only; Bind never runs a solver.
        var graph = archive with { RuntimeId = "12345" };
        var arguments = JsonSerializer.SerializeToElement(new { span_m = span, height_m = height, rib_count = ribs });
        var binding = new GhSkillParameterBinder().Bind(skill, arguments, graph);
        Assert.False(binding.ReadOnly);
        Assert.Equal(skill.ResolvedEntryScriptPath, binding.DefinitionPath);
        Assert.Equal(3, binding.Patches.Count);
        Assert.All(binding.Patches, patch =>
        {
            Assert.True(patch.ClampedOrValid, patch.Reason);
            var slider = Assert.Single(graph.Parameters, parameter => parameter.InstanceGuid == patch.InstanceGuid);
            Assert.Equal(slider.NickName, patch.Target);
            Assert.Equal(arguments.GetProperty(slider.NickName).GetDecimal(), patch.Value!.Value.GetDecimal());
            var rule = skill.Parameters.GetProperty("properties").GetProperty(slider.NickName);
            Assert.Equal(rule.GetProperty("minimum").GetDecimal(), slider.Min);
            Assert.Equal(rule.GetProperty("maximum").GetDecimal(), slider.Max);
        });
        Assert.Equal(GhSliderAccuracy.Integer, graph.Parameters.Single(parameter => parameter.NickName == "rib_count").Accuracy);
        var descriptor = new GhSkillParameterBinder().ToToolDescriptor(skill, "skill_pavilion_canopy", skill.Description);
        Assert.True(descriptor.Destructive);
        Assert.False(descriptor.ReadOnly);
    }

    [Theory]
    [InlineData("{\"span_m\":1.99,\"height_m\":3,\"rib_count\":7}")]
    [InlineData("{\"span_m\":20.01,\"height_m\":3,\"rib_count\":7}")]
    [InlineData("{\"span_m\":6,\"height_m\":1.99,\"rib_count\":7}")]
    [InlineData("{\"span_m\":6,\"height_m\":8.01,\"rib_count\":7}")]
    [InlineData("{\"span_m\":6,\"height_m\":3,\"rib_count\":1}")]
    [InlineData("{\"span_m\":6,\"height_m\":3,\"rib_count\":33}")]
    [InlineData("{\"span_m\":6,\"height_m\":3,\"rib_count\":7.5}")]
    [InlineData("{\"span_m\":6,\"height_m\":3}")]
    [InlineData("{\"span_m\":6,\"height_m\":3,\"rib_count\":7,\"unknown\":1}")]
    public void RejectsOutOfBoundsOrIncompleteCanopyArgumentsWithoutChangingArchivedValues(string json)
    {
        var (skill, archive) = Canopy();
        var before = archive.Parameters.Select(parameter => parameter.CurrentValue.GetRawText()).ToArray();
        var error = Assert.Throws<InvalidOperationException>(() => new GhSkillParameterBinder().Bind(
            skill, JsonSerializer.Deserialize<JsonElement>(json), archive with { RuntimeId = "12345" }));
        Assert.Equal("gh.skill.invalid", error.Data["i18nKey"]);
        Assert.Equal(before, archive.Parameters.Select(parameter => parameter.CurrentValue.GetRawText()));
    }

    [Fact]
    public void EnforcesSliderPrecisionAndTheAlreadyOpenDefinitionBoundary()
    {
        var (skill, archive) = Canopy();
        var binder = new GhSkillParameterBinder();
        var args = JsonSerializer.SerializeToElement(new { span_m = 6.001, height_m = 3, rib_count = 7 });
        Assert.Equal("gh.skill.definition", Assert.Throws<InvalidOperationException>(() => binder.Bind(skill, args, archive)).Data["i18nKey"]);
        var binding = binder.Bind(skill, args, archive with { RuntimeId = "12345" });
        Assert.Equal("gh.patch.precision", binding.Patches.Single(patch => patch.Target == "span_m").ReasonKey);
        Assert.False(binding.Patches.Single(patch => patch.Target == "span_m").ClampedOrValid);
        Assert.Equal("gh.skill.definition", Assert.Throws<InvalidOperationException>(() => binder.Bind(skill, args,
            archive with { RuntimeId = "12345", DefinitionPath = Path.Combine(skill.RootDirectory, "other.ghx") })).Data["i18nKey"]);
    }

    private static (SkillDefinition Skill, GhGraphSnapshot Graph) Canopy()
    {
        var skill = Example("pavilion-canopy");
        return (skill, new GhxGraphParser().ParseFile(skill.ResolvedEntryScriptPath!));
    }

    private static SkillDefinition Example(string id) => new SkillLoader().Load(ExamplesRoot()).Skills.Single(skill => skill.Id == id);

    private static string ExamplesRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "docs", "specs", "S5-02-community-skills-and-live-bench.md")))
                return Path.Combine(current.FullName, "skills", "examples");
        throw new InvalidOperationException("The repository skills/examples directory was not found.");
    }
}
