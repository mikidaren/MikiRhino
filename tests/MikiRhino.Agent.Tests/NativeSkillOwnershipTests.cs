using MikiRhino.Agent.Session;
using MikiRhino.Host.Abstractions;
using MikiRhino.OpenBim;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using MikiRhino.Skills.Model;
using MikiRhino.Tools.Analysis;
using MikiRhino.Tools.Drawing;
using MikiRhino.Tools.Grasshopper;
using MikiRhino.Tools.Ifc;
using MikiRhino.Tools.Options;
using MikiRhino.Tools.Project;
using MikiRhino.Tools.Site;
using MikiRhino.Tools.Sync;
using MikiRhino.Tools.Toolkit;

namespace MikiRhino.Agent.Tests;

public sealed class NativeSkillOwnershipTests
{
    [Theory]
    [InlineData("en")]
    [InlineData("zh-CN")]
    public void RealInstallationOwnsEveryNonCoreNativeSchemaIncludingAliasesAndOptionalIfc(string locale)
    {
        var catalog = LoadInstallation();
        var tools = NativeTools(locale);
        var coreNames = InProcessToolDefinitions.All.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        var nativeSkills = tools.Where(tool => !coreNames.Contains(tool.Name)).ToArray();
        Assert.NotEmpty(nativeSkills);
        Assert.Equal(tools.Count, tools.Select(tool => tool.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(nativeSkills, tool => tool.Name == "openbim_export_ifc");
        Assert.Contains(nativeSkills, tool => tool.Name == "drawing_create_section");
        Assert.Contains(nativeSkills, tool => tool.Name == "drawing_create_layout");
        var unownedNames = nativeSkills.Where(tool =>
            !catalog.Skills.Any(skill => skill.Tools.Contains(tool.Name, StringComparer.Ordinal))).Select(tool => tool.Name);
        Assert.Empty(unownedNames);

        var registry = new SkillActivationRegistry(catalog);
        Assert.All(coreNames, name => Assert.True(registry.CanInvoke(name, progressive: true)));
        foreach (var skill in catalog.EnabledSkills) Assert.True(registry.Activate(skill.Id));
        Assert.All(tools, tool => Assert.True(registry.CanInvoke(tool.Name, progressive: true),
            $"Native tool '{tool.Name}' remains unavailable after its installed owners are activated."));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisablingDrawingOmitsAndRejectsEveryDrawingSchemaIncludingLegacyAliases(bool progressive)
    {
        var catalog = LoadInstallation(disabledSkillIds: ["drawing-pack"]);
        var registry = new SkillActivationRegistry(catalog);
        Assert.False(registry.Activate("drawing-pack"));
        Assert.False(registry.CanInvoke(SkillCatalog.ToolName("drawing-pack"), progressive));
        Assert.Null(catalog.ResolveSlashInvocation("/drawing"));
        Assert.DoesNotContain(catalog.ToToolDescriptions(), tool => tool.SkillId == "drawing-pack");
        AssertDrawingUnavailable(registry, progressive);
        Assert.Contains(registry.Filter(NativeTools("en"), progressive, "en"), tool => tool.Name == "get_scene_summary");
    }

    [Theory]
    [InlineData(SkillScope.UserGlobal, false)]
    [InlineData(SkillScope.UserGlobal, true)]
    [InlineData(SkillScope.ProjectLocal, false)]
    [InlineData(SkillScope.ProjectLocal, true)]
    public void LegacyLocalOverrideWithoutToolsNeverUnlocksNativeDrawingEvenAfterActivation(SkillScope scope, bool overrideByCommand)
    {
        var root = Path.Combine(Path.GetTempPath(), "miki-native-ownership-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, "drawing")).FullName;
            var id = overrideByCommand ? "local-drawing" : "drawing-pack";
            var slashCommand = overrideByCommand ? "/drawing" : "/local-drawing";
            File.WriteAllText(Path.Combine(folder, "SKILL.md"), $$"""
                ---
                id: {{id}}
                name: Local drawing guidance
                version: 1.0.0
                slashCommand: {{slashCommand}}
                description: Existing project guidance without S9 metadata.
                executionMode: prompt
                rhinoVersions: ["8", "9"]
                ---
                Inspect the scene before preparing drawings.
                """);
            var catalog = LoadInstallation(localRoot: root, localScope: scope);
            var overridden = Assert.IsType<SkillDefinition>(catalog.GetById(id));
            Assert.Equal(scope, overridden.Scope);
            Assert.Empty(overridden.Tools);
            Assert.DoesNotContain(catalog.Skills, skill => skill.Id == "drawing-pack" && skill.Scope == SkillScope.BuiltIn);

            var registry = new SkillActivationRegistry(catalog);
            AssertDrawingUnavailable(registry, progressive: false);
            AssertDrawingUnavailable(registry, progressive: true);
            Assert.True(registry.Activate(id));
            Assert.True(registry.CanInvoke(SkillCatalog.ToolName(id), progressive: true));
            AssertDrawingUnavailable(registry, progressive: false);
            AssertDrawingUnavailable(registry, progressive: true);

            var disabled = new SkillActivationRegistry(new SkillCatalog(catalog.Skills, [id]));
            Assert.False(disabled.Activate(id));
            Assert.False(disabled.CanInvoke(SkillCatalog.ToolName(id), progressive: true));
            AssertDrawingUnavailable(disabled, progressive: false);
            AssertDrawingUnavailable(disabled, progressive: true);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private static void AssertDrawingUnavailable(SkillActivationRegistry registry, bool progressive)
    {
        var names = DrawingToolDefinitions.ForLocale("en").Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);
        Assert.All(names, name => Assert.False(registry.CanInvoke(name, progressive),
            $"Disabled or unowned drawing tool '{name}' can still be invoked (progressive={progressive})."));
        Assert.DoesNotContain(registry.Filter(NativeTools("en"), progressive, "en"), tool => names.Contains(tool.Name));
    }

    private static SkillCatalog LoadInstallation(IEnumerable<string>? disabledSkillIds = null, string? localRoot = null,
        SkillScope localScope = SkillScope.ProjectLocal)
    {
        var loaded = new SkillLoader().LoadInstallation(FindSkillsRoot(),
            localScope == SkillScope.UserGlobal ? localRoot : null,
            localScope == SkillScope.ProjectLocal ? localRoot : null);
        Assert.Empty(loaded.Errors);
        return new SkillCatalog(loaded.Skills, disabledSkillIds);
    }

    private static string FindSkillsRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "MikiRhino.sln")) &&
                Directory.Exists(Path.Combine(current.FullName, "skills", "packs")))
                return Path.Combine(current.FullName, "skills");
        throw new InvalidOperationException("The actual repository skill installation was not found.");
    }

    // Match every pure native definition used by InProcessCadTools, including IFC even when no runtime engine is installed.
    private static IReadOnlyList<ToolDescriptor> NativeTools(string locale) =>
    [
        .. InProcessToolDefinitions.ForLocale(locale),
        .. OpenBimToolDefinitions.ForLocale(locale),
        .. ProjectAndRenderToolDefinitions.ForLocale(locale),
        .. DrawingToolDefinitions.ForLocale(locale),
        .. SyncToolDefinitions.ForLocale(locale),
        .. GrasshopperToolDefinitions.ForLocale(locale),
        .. SiteToolDefinitions.ForLocale(locale),
        .. OptionsToolDefinitions.ForLocale(locale),
        .. AnalysisToolDefinitions.ForLocale(locale),
        .. ToolkitToolDefinitions.ForLocale(locale),
        .. IfcToolDefinitions.ForLocale(locale),
    ];
}
