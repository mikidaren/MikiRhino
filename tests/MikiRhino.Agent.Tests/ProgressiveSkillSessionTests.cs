using System.Text.Json;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Host.Abstractions;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Model;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Tests;

public sealed partial class ModelingSessionTests
{
    [Fact]
    public async Task ProgressiveDiscoveryLoadsGuidanceThenUnlocksToolsWithApprovalAndReadback()
    {
        var provider = new FakeProvider(
            [Call(0, "find", "find_skills", """{"query":"立面"}"""), new CompletedReason("tool_calls")],
            [Call(0, "activate", "activate_skill", """{"skillId":"panelize"}"""), new CompletedReason("tool_calls")],
            [Call(0, "build", "create_box", "{}"), Call(1, "read", "inspect_geometry", "{}"), new CompletedReason("tool_calls")],
            [new TextDelta("Verified panels."), new CompletedReason("stop")]);
        var tools = new FakeTools(); var approvals = new List<MikiRhino.Agent.Safety.ApprovalRequest>();
        var session = new ModelingSession(provider, new CountingSecrets(), tools, Gate(approvals), skillCatalog: PackCatalog());
        var result = await session.RunAsync("Panelize the facade.", Endpoint, Snapshot,
            new ModelingRunOptions(ArchitecturalMode: false, ProgressiveSkillDiscovery: true));
        Assert.Equal("completed", result.Outcome);
        Assert.Contains(provider.Requests[0].Tools!, tool => tool.Name == "find_skills");
        Assert.Contains("panelize | /panelize | Panelize / 立面分格", provider.Requests[0].SystemPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain(provider.Requests[0].Tools!, tool => tool.Name == "create_box");
        Assert.DoesNotContain(provider.Requests[1].Tools!, tool => tool.Name == "create_box");
        Assert.Contains(provider.Requests[2].Tools!, tool => tool.Name == "create_box");
        Assert.Contains(provider.Requests[2].Messages.SelectMany(message => message.Content).OfType<ToolResultPart>(), row => row.Content.Contains("Review panel tolerance", StringComparison.Ordinal));
        Assert.Equal(new[] { "create_box", "inspect_geometry" }, tools.Calls.Select(call => call.Name));
        Assert.Single(approvals);
        Assert.True(session.Workflow.HasFreshReadback);
        session.Clear();
        Assert.False(session.SkillActivation!.IsActive("panelize"));
    }

    [Fact]
    public async Task DisabledSkillCannotBeFoundActivatedOrCalledByGuessingNativeAndSkillNames()
    {
        var provider = new FakeProvider(
            [Call(0, "find", "find_skills", """{"query":"panelize"}"""),
             Call(1, "activate", "activate_skill", """{"skillId":"panelize"}"""),
             Call(2, "guess", "create_box", "{}"), Call(3, "guess-skill", "skill_panelize", "{}"), new CompletedReason("tool_calls")],
            [new TextDelta("The pack is disabled."), new CompletedReason("stop")]);
        var tools = new FakeTools(); var approvals = new List<MikiRhino.Agent.Safety.ApprovalRequest>();
        var session = new ModelingSession(provider, new CountingSecrets(), tools, Gate(approvals), skillCatalog: PackCatalog(disabled: true));
        var result = await session.RunAsync("Use panelize.", Endpoint, Snapshot,
            new ModelingRunOptions(ArchitecturalMode: false, ProgressiveSkillDiscovery: true));
        Assert.Equal("completed", result.Outcome); Assert.Empty(tools.Calls); Assert.Empty(approvals);
        Assert.DoesNotContain("panelize | /panelize", provider.Requests[0].SystemPrompt, StringComparison.Ordinal);
        var results = session.History.SelectMany(message => message.Content).OfType<ToolResultPart>().ToArray();
        using var find = JsonDocument.Parse(results[0].Content);
        Assert.Equal("[]", find.RootElement.GetProperty("content").GetString());
        Assert.All(results.Skip(1), item => Assert.True(item.IsError));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task LegacyOptionsOrMissingCatalogPreserveAllExistingToolSchemas(bool progressive, bool attachCatalog)
    {
        var provider = new FakeProvider([new TextDelta("Ready."), new CompletedReason("stop")]);
        var session = new ModelingSession(provider, new CountingSecrets(), new FakeTools(), Gate([]), skillCatalog: attachCatalog ? PackCatalog() : null);
        var result = await session.RunAsync("Hello.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false, ProgressiveSkillDiscovery: progressive));
        Assert.Equal("completed", result.Outcome);
        Assert.Contains(provider.Requests[0].Tools!, tool => tool.Name == "create_box");
        Assert.DoesNotContain(provider.Requests[0].Tools!, tool => tool.Name == "find_skills");
    }

    [Fact]
    public void AlwaysOnSharedOwnershipAndInvalidDiscoveryArgumentsFailSafely()
    {
        var registry = new SkillActivationRegistry(PackCatalog(alwaysOn: true, disabled: true));
        Assert.True(registry.IsActive("geometry-audit")); Assert.True(registry.CanInvoke("create_box", true));
        Assert.False(registry.Activate("missing"));
        Assert.False(registry.Invoke("find_skills", JsonSerializer.Deserialize<JsonElement>("""{"query":"test","limit":500}"""), "en").Success);
        Assert.False(registry.Invoke("activate_skill", JsonSerializer.Deserialize<JsonElement>("""{"skillId":"panelize","extra":true}"""), "en").Success);
    }

    [Fact]
    public void DefaultModelCallBudgetAndExplicitOverridesArePreserved()
    {
        var defaults = new ModelingRunOptions();
        Assert.Equal(36, defaults.MaxModelCalls);
        Assert.False(defaults.YoloMode);
        defaults.Validate();
        new ModelingRunOptions(MaxModelCalls: 1).Validate();
        new ModelingRunOptions(MaxModelCalls: 100).Validate();
        Assert.Throws<InvalidOperationException>(() => new ModelingRunOptions(MaxModelCalls: 101).Validate());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecutionModePromptReflectsRunOptions(bool yolo)
    {
        var provider = new FakeProvider([new TextDelta("Ready."), new CompletedReason("stop")]);
        var gate = Gate([]);
        if (yolo) gate.Mode = MikiRhino.Agent.Safety.ExecutionMode.YoloAutoApprove;
        var session = new ModelingSession(provider, new CountingSecrets(), new FakeTools(), gate);
        await session.RunAsync("Hello.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false, YoloMode: yolo));
        var prompt = Assert.Single(provider.Requests).SystemPrompt;
        Assert.Equal(yolo, prompt.Contains("Current execution mode: YOLO", StringComparison.Ordinal));
        if (yolo)
        {
            Assert.Contains("gh_bake_outputs", prompt, StringComparison.Ordinal);
            Assert.Contains("fresh readback", prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BatchActivationIsAtomicAndPreservesLegacySingleResponse()
    {
        var panel = Assert.Single(PackCatalog().Skills);
        var site = panel with { Id = "site", SlashCommand = "/site", Name = "Site", NameZh = "场地",
            Tools = ["site_fetch_osm"], BodyMarkdown = "Fetch approved site context." };
        var hidden = panel with { Id = "hidden-pack", SlashCommand = "/hidden-pack" };
        var registry = new SkillActivationRegistry(new SkillCatalog([panel, site, hidden], ["hidden-pack"]));
        ToolCallResult Activate(string json) => registry.Invoke("activate_skill", JsonSerializer.Deserialize<JsonElement>(json), "en");
        Assert.False(Activate("""{"skillIds":["panelize","hidden-pack"]}""").Success);
        Assert.False(registry.IsActive("panelize"));
        Assert.False(registry.IsActive("hidden-pack"));
        Assert.False(Activate("""{"skillIds":[]}""").Success);
        Assert.False(Activate("""{"skillId":"panelize","skillIds":["site"]}""").Success);
        var result = Activate("""{"skillIds":["panelize","site"]}""");
        Assert.True(result.Success);
        Assert.True(registry.IsActive("panelize"));
        Assert.True(registry.IsActive("site"));
        Assert.False(registry.CanInvoke("skill_hidden_pack", true));
        using var batch = JsonDocument.Parse(result.ContentText);
        Assert.Equal(2, batch.RootElement.GetProperty("skills").GetArrayLength());
        Assert.Contains("Review panel tolerance", result.ContentText, StringComparison.Ordinal);
        Assert.Contains("skill_site", result.ContentText, StringComparison.Ordinal);
        using var single = JsonDocument.Parse(Activate("""{"skillId":"site"}""").ContentText);
        Assert.Equal("site", single.RootElement.GetProperty("id").GetString());
        Assert.True(single.RootElement.TryGetProperty("guidance", out _));
        Assert.True(single.RootElement.TryGetProperty("tools", out _));
    }

    private static SkillCatalog PackCatalog(bool disabled = false, bool alwaysOn = false) => new([new SkillDefinition
    {
        Id = alwaysOn ? "geometry-audit" : "panelize", Name = "Panelize", NameZh = "立面分格", Version = "1.0.0", SlashCommand = alwaysOn ? "/audit" : "/panelize",
        Description = "Facade panels.", RhinoVersions = ["8", "9"], RootDirectory = Path.GetTempPath(),
        Tools = ["create_box"], AlwaysOn = alwaysOn, Category = alwaysOn ? "core" : "architecture", BodyMarkdown = "Review panel tolerance before committing."
    }], disabled ? [alwaysOn ? "geometry-audit" : "panelize"] : []);
}
