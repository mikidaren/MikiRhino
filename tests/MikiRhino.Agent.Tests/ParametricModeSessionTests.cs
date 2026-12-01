using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Agent.Localization;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Tests;

public sealed class ParametricModeSessionTests
{
    [Theory]
    [InlineData("en", true)]
    [InlineData("zh-CN", true)]
    [InlineData("en", false)]
    [InlineData("zh-CN", false)]
    public async Task ModeOnlyAddsLocalizedGuidanceToTheActualProviderRequest(string locale, bool enabled)
    {
        var provider = new RecordingProvider();
        var session = new ModelingSession(provider, new InMemorySecretStore(), new NoTools(),
            new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => Task.FromResult(false)));
        var result = await session.RunAsync("Explore the form", new(ProviderKind.OpenAiCompatible, "https://example.com/v1", "model"),
            new(42, "Tower.3dm", "Meters", 0.001, "Perspective", 1, 0),
            new ModelingRunOptions(ArchitecturalMode: true, Locale: locale, ParametricMode: enabled));
        Assert.Equal("completed", result.Outcome);
        var prompt = Assert.Single(provider.Requests).SystemPrompt;
        Assert.Contains(AgentI18n.Text("session.basePrompt", locale), prompt);
        Assert.Contains(AgentI18n.Text("session.architecturalPrompt", locale), prompt);
        var instruction = AgentI18n.Text("session.parametricPrompt", locale);
        if (enabled)
        {
            Assert.Contains(instruction, prompt);
            Assert.Contains("gh_build_graph", instruction); Assert.Contains("gh_patch_graph", instruction);
            Assert.Contains("skills/parametric/*", instruction); Assert.Contains("gh_bake_outputs", instruction);
        }
        else Assert.DoesNotContain(instruction, prompt);
        Assert.False(new ModelingRunOptions().ParametricMode);
    }

    [Fact]
    public async Task ChangingModeOnTheNextTurnDoesNotLeaveStaleSystemGuidance()
    {
        var provider = new RecordingProvider();
        var session = new ModelingSession(provider, new InMemorySecretStore(), new NoTools(),
            new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => Task.FromResult(false)));
        var endpoint = new ProviderEndpointConfig(ProviderKind.OpenAiCompatible, "https://example.com/v1", "model");
        var document = new DocumentSnapshot(42, "Tower.3dm", "Meters", 0.001, "Perspective", 1, 0);
        await session.RunAsync("Explore", endpoint, document, new ModelingRunOptions(ParametricMode: true));
        await session.RunAsync("Direct geometry please", endpoint, document, new ModelingRunOptions(ParametricMode: false));
        Assert.Equal(2, provider.Requests.Count);
        Assert.Contains(AgentI18n.Text("session.parametricPrompt"), provider.Requests[0].SystemPrompt);
        Assert.DoesNotContain(AgentI18n.Text("session.parametricPrompt"), provider.Requests[1].SystemPrompt);
        Assert.Contains(provider.Requests[1].Messages.SelectMany(message => message.Content).OfType<TextPart>(), part => part.Text == "Explore");
    }

    private sealed class RecordingProvider : IModelProvider
    {
        public ProviderKind Kind => ProviderKind.OpenAiCompatible;
        public List<ChatCompletionRequest> Requests { get; } = [];
        public Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ModelDescriptor>>([]);
        public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey,
            ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); Requests.Add(request); await Task.Yield();
            yield return new TextDelta("Ready to explore."); yield return new CompletedReason("stop");
        }
    }
    private sealed class NoTools : IToolRegistry
    {
        public IReadOnlyList<ToolDescriptor> ListTools() => [];
        public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context) => throw new InvalidOperationException("Unexpected tool execution.");
    }
}
