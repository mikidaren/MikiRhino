using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using MikiRhino.Plugin.Host;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Grasshopper.Engines;
using MikiRhino.Tools.Grasshopper.Models;

namespace MikiRhino.Tools.Grasshopper.Tests;

public sealed class GrasshopperParametricSkillTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("miki-parametric").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Theory]
    [InlineData("adaptive-facade")]
    [InlineData("solar-courtyard")]
    [InlineData("twisted-tower")]
    [InlineData("waffle-canopy")]
    public void AcceptsOnlyThePackagedCanonicalArchiveAndItsMatchingRecipe(string slug)
    {
        var skill = Install(slug);
        var source = Assert.IsType<GrasshopperParametricSkillSource>(GrasshopperParametricSkillSource.Read(skill, _root, "en"));
        Assert.Equal(skill.ResolvedEntryScriptPath, source.ArchivePath);
        Assert.NotEmpty(source.Plan.Recipe.BakeTargets!);
        Assert.Equal(source.Archive, new GhGraphCompiler().CompileToGhx(source.Plan.Recipe,
            new GhAutoLayoutEngine().Layout(source.Plan.Recipe)));
        source.RequireUnchanged("en");
        var graph = new GhxGraphParser().Parse(source.Archive) with { RuntimeId = "42", DefinitionPath = source.ArchivePath };
        Assert.Empty(new GhSkillParameterBinder().Bind(skill, JsonSerializer.SerializeToElement(new { }), graph).Patches);
        var error = Assert.Throws<InvalidOperationException>(() => new GhSkillParameterBinder().Bind(skill,
            JsonSerializer.SerializeToElement(new { }), graph with { DefinitionPath = Path.Combine(_root, "copy.ghx") }));
        Assert.Equal("gh.skill.definition", error.Data["i18nKey"]);
    }

    [Theory]
    [InlineData(SkillScope.UserGlobal)]
    [InlineData(SkillScope.ProjectLocal)]
    public void AUserSkillWithTheSameIdentifierCannotConferOwnership(SkillScope scope)
    {
        var skill = Install("twisted-tower");
        Assert.Null(GrasshopperParametricSkillSource.Read(skill with { Scope = scope }, _root, "en"));
        Assert.Null(GrasshopperParametricSkillSource.Read(skill with { Id = "custom-template" }, _root, "en"));
    }

    [Fact]
    public void ACanonicalCopyOutsideTheInstallationOrUnderAnotherFilenameCannotConferOwnership()
    {
        var skill = Install("twisted-tower");
        AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill, Path.Combine(_root, "elsewhere"), "en"));
        var copy = Path.Combine(skill.RootDirectory, "copy.ghx");
        File.Copy(skill.ResolvedEntryScriptPath!, copy);
        AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill with { EntryScript = "copy.ghx", ResolvedEntryScriptPath = copy }, _root, "en"));
    }

    [Fact]
    public void AModifiedRecipeAndItsOwnValidCompilerArchiveCannotSpoofThePackage()
    {
        var skill = Install("twisted-tower");
        var source = GrasshopperParametricSkillSource.Read(skill, _root, "en")!;
        var recipe = source.Plan.Recipe with { Name = "Changed Tower" };
        var archive = new GhGraphCompiler().CompileToGhx(recipe, new GhAutoLayoutEngine().Layout(recipe));
        Assert.NotEqual(source.Archive, archive);
        _ = new GhGraphCompiler().ReadRecipe(archive);
        File.WriteAllText(source.RecipePath, JsonSerializer.Serialize(recipe, GhRecipeJson.Options));
        File.WriteAllText(source.ArchivePath, archive);
        AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill, _root, "en"));
    }

    [Fact]
    public void TheSidecarRecipeMustCompileToTheExactPinnedArchive()
    {
        var skill = Install("solar-courtyard");
        var source = GrasshopperParametricSkillSource.Read(skill, _root, "en")!;
        File.WriteAllText(source.RecipePath, JsonSerializer.Serialize(source.Plan.Recipe with { Description = "Changed" }, GhRecipeJson.Options));
        AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill, _root, "en"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CapturedSourceRejectsEitherFileChangingBeforeReadback(bool archive)
    {
        var skill = Install("waffle-canopy");
        var source = GrasshopperParametricSkillSource.Read(skill, _root, "en")!;
        File.AppendAllText(archive ? source.ArchivePath : source.RecipePath, " ");
        var error = Assert.Throws<InvalidOperationException>(() => source.RequireUnchanged("en"));
        Assert.Equal("gh.documentChanged", error.Data["i18nKey"]);
    }

    [Fact]
    public void RefusesLinkedTemplateDirectories()
    {
        var skill = Install("twisted-tower");
        var outside = Path.Combine(_root, "outside");
        Directory.Move(skill.RootDirectory, outside);
        if (OperatingSystem.IsWindows())
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {
                ArgumentList = { "/d", "/c", "mklink", "/J", skill.RootDirectory, outside }, UseShellExecute = false
            });
            Assert.NotNull(process);
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else Directory.CreateSymbolicLink(skill.RootDirectory, outside);
        try { Assert.Throws<InvalidOperationException>(() => GrasshopperParametricSkillSource.Read(skill, _root, "en")); }
        finally { Directory.Delete(skill.RootDirectory); }
    }

    [Fact]
    public void RefusesLinkedOrMissingSidecarsAndOversizedArchives()
    {
        var skill = Install("adaptive-facade");
        var path = Path.Combine(skill.RootDirectory, "recipe.json");
        var outside = Path.Combine(_root, "recipe.json");
        File.Move(path, outside);
        AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill, _root, "en"));
        if (!OperatingSystem.IsWindows())
        {
            File.CreateSymbolicLink(path, outside);
            AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill, _root, "en"));
            File.Delete(path);
            File.CreateSymbolicLink(path, Path.Combine(_root, "missing.json"));
            AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill, _root, "en"));
            File.Delete(path);
        }
        File.Move(outside, path);
        File.WriteAllBytes(skill.ResolvedEntryScriptPath!, new byte[1024 * 1024 + 1]);
        AssertUnmanaged(() => GrasshopperParametricSkillSource.Read(skill, _root, "en"));
    }

    [Fact]
    public void AllowsOnlySelectionAndTheCurrentNumericValueOfAnActualSlider()
    {
        var original = GrasshopperParametricSkillState.Fingerprint(State, slider: true);
        var changed = Edit(State, "Value", "42");
        changed = Edit(changed, "Selected", "true");
        Assert.Equal(original, GrasshopperParametricSkillState.Fingerprint(changed, slider: true));
        Assert.NotEqual(GrasshopperParametricSkillState.Fingerprint(State, slider: false),
            GrasshopperParametricSkillState.Fingerprint(changed, slider: false));
        var withoutSelection = XElement.Parse(changed);
        withoutSelection.Descendants("item").Single(item => (string?)item.Attribute("name") == "Selected").Remove();
        Assert.Equal(original, GrasshopperParametricSkillState.Fingerprint(withoutSelection.ToString(), slider: true));
    }

    [Theory]
    [InlineData("Min", "-100")]
    [InlineData("Max", "1000")]
    [InlineData("Digits", "4")]
    [InlineData("Interval", "0")]
    [InlineData("Expression", "x + 1")]
    [InlineData("Source", "c515cb23-aae1-4984-94ca-cd79a4cda243")]
    [InlineData("Object", "c515cb23-aae1-4984-94ca-cd79a4cda243")]
    [InlineData("Access", "1")]
    [InlineData("Optional", "true")]
    [InlineData("TypeHint", "float")]
    [InlineData("Mapping", "Flatten")]
    [InlineData("Script", "a = x + y\n ")]
    [InlineData("UserText", "Changed panel")]
    [InlineData("Pivot", "101,100")]
    [InlineData("NickName", "Changed name")]
    [InlineData("Locked", "true")]
    public void PersistentBehaviorAndIdentityEditsAreNeverNormalizedAway(string name, string value)
    {
        Assert.NotEqual(GrasshopperParametricSkillState.Fingerprint(State, slider: true),
            GrasshopperParametricSkillState.Fingerprint(Edit(State, name, value), slider: true));
    }

    [Fact]
    public void RejectsExternalXmlEntitiesAndAmbiguousSliderValues()
    {
        Assert.Throws<XmlException>(() => GrasshopperParametricSkillState.Fingerprint(
            "<!DOCTYPE chunk [<!ENTITY x SYSTEM 'file:///private'>]><chunk>&x;</chunk>", slider: false));
        var root = XElement.Parse(State);
        var value = root.Descendants("item").Single(item => (string?)item.Attribute("name") == "Value");
        value.AddAfterSelf(new XElement(value));
        Assert.Throws<InvalidOperationException>(() => GrasshopperParametricSkillState.Fingerprint(root.ToString(), slider: true));
    }

    [Fact]
    public void MaterializesExpiredMemberAndGroupLayoutBeforeComparingExactPersistentState()
    {
        var reference = new LayoutState("<chunk><items><item name='Pivot'>10</item><item name='Bounds'>saved</item></items></chunk>");
        var live = new LayoutState("<chunk><items><item name='Pivot'>10</item><item name='Bounds'>derived:10</item></items></chunk>");
        var referenceGroup = new LayoutState("<chunk><items><item name='Bounds'>saved group</item></items></chunk>", reference);
        var liveGroup = new LayoutState("<chunk><items><item name='Bounds'>group:derived:10</item></items></chunk>", live);
        string Hash(LayoutState state) => GrasshopperParametricSkillState.Fingerprint(state.Xml.ToString(), slider: false);
        Assert.NotEqual(Hash(reference), Hash(live));
        foreach (var objects in new[] { new[] { referenceGroup, reference }, new[] { liveGroup, live } })
            GrasshopperParametricSkillState.NormalizeLayout(objects, state => state.Member is not null, state => state.PerformLayout());
        Assert.Equal(Hash(reference), Hash(live));
        Assert.Equal(Hash(referenceGroup), Hash(liveGroup));
        live.Xml.Descendants("item").Single(item => (string?)item.Attribute("name") == "Pivot").Value = "11";
        GrasshopperParametricSkillState.NormalizeLayout(new[] { liveGroup, live }, state => state.Member is not null, state => state.PerformLayout());
        Assert.NotEqual(Hash(reference), Hash(live));
        Assert.NotEqual(Hash(referenceGroup), Hash(liveGroup));
    }

    [Fact]
    public void MatchesTheWholeObjectSetIncludingNativeTypeAndAllScriptSources()
    {
        var first = new GrasshopperParametricObject(Guid.NewGuid(), Guid.NewGuid(), "Native.Python", "state", "code/additional/using");
        var second = new GrasshopperParametricObject(Guid.NewGuid(), Guid.NewGuid(), "Native.Group", "group", null);
        GrasshopperParametricObject[] expected = [first, second];
        GrasshopperParametricSkillState.RequireSame(expected, [second, first], "en");
        foreach (var changed in new[] { first with { Id = Guid.NewGuid() }, first with { TypeId = Guid.NewGuid() },
            first with { RuntimeType = "Other.Component" }, first with { StateHash = "different" }, first with { ScriptHash = "other source" } })
            AssertUnmanaged(() => GrasshopperParametricSkillState.RequireSame(expected, [changed, second], "en"));
        AssertUnmanaged(() => GrasshopperParametricSkillState.RequireSame(expected, [first], "en"));
        AssertUnmanaged(() => GrasshopperParametricSkillState.RequireSame(expected, [first, second, second], "en"));
        AssertUnmanaged(() => GrasshopperParametricSkillState.RequireSame(expected, [first, first], "en"));
    }

    private SkillDefinition Install(string slug)
    {
        var repository = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(repository.FullName, "MikiRhino.sln")))
            repository = repository.Parent ?? throw new InvalidOperationException("Repository root not found.");
        var source = Path.Combine(repository.FullName, "skills", "parametric", slug);
        var folder = Directory.CreateDirectory(Path.Combine(_root, "skills", "parametric", slug)).FullName;
        foreach (var name in new[] { "SKILL.md", "recipe.json", slug + ".ghx" })
            File.Copy(Path.Combine(source, name), Path.Combine(folder, name));
        var parsed = new SkillParser().Parse(File.ReadAllText(Path.Combine(folder, "SKILL.md")), folder);
        Assert.Empty(parsed.Errors);
        return Assert.IsType<SkillDefinition>(parsed.Skill);
    }

    private static void AssertUnmanaged(Action action)
    {
        Assert.Equal("gh.graphUnmanaged", Assert.Throws<InvalidOperationException>(action).Data["i18nKey"]);
    }

    private static string Edit(string xml, string name, string value)
    {
        var root = XElement.Parse(xml, LoadOptions.PreserveWhitespace);
        root.Descendants("item").Single(item => (string?)item.Attribute("name") == name).Value = value;
        return root.ToString();
    }

    // Portable host-callback contract: this does not substitute for Rhino's native layout engine.
    private sealed class LayoutState(string xml, LayoutState? member = null)
    {
        internal XElement Xml { get; } = XElement.Parse(xml);
        internal LayoutState? Member { get; } = member;
        internal void PerformLayout()
        {
            var bounds = Xml.Descendants("item").Single(item => (string?)item.Attribute("name") == "Bounds");
            bounds.Value = Member is null ? "derived:" + Xml.Descendants("item").Single(item => (string?)item.Attribute("name") == "Pivot").Value
                : "group:" + Member.Xml.Descendants("item").Single(item => (string?)item.Attribute("name") == "Bounds").Value;
        }
    }

    private const string State = """
        <chunk name="ParametricSkill"><items>
          <item name="NickName">width_m</item><item name="Locked">false</item>
          <item name="Script">a = x + y
        </item><item name="UserText">Panel value</item>
        </items><chunks>
          <chunk name="Attributes"><items count="2"><item name="Selected" type_name="gh_bool">false</item><item name="Pivot">100,100</item></items></chunk>
          <chunk name="Slider"><items count="6"><item name="Value" type_name="gh_double">24</item><item name="Min">12</item><item name="Max">60</item><item name="Digits">1</item><item name="Interval">1</item><item name="Expression"></item></items></chunk>
          <chunk name="Input"><items><item name="Source">94f59892-0cbb-4487-99f9-be8fc89858e2</item><item name="Access">0</item><item name="Optional">false</item><item name="TypeHint">object</item><item name="Mapping">None</item></items></chunk>
          <chunk name="Group"><items><item name="Object">94f59892-0cbb-4487-99f9-be8fc89858e2</item></items></chunk>
        </chunks></chunk>
        """;
}
