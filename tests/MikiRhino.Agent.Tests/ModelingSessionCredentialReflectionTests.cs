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

public sealed class ModelingSessionCredentialReflectionTests
{
    private const string Secret = "native-private-token";
    private static readonly ProviderEndpointConfig Endpoint = new(ProviderKind.OpenAiCompatible, "https://example.test/v1", "model");
    private static readonly DocumentSnapshot Snapshot = new(42, "Reflection.3dm", "Millimeters", 0.01, "Perspective", 1, 0);

    [Fact]
    public async Task SplitTextCredentialIsRejectedBeforeVisibleCallbacksOrHistory()
    {
        await AssertRejected(Secret, [new TextDelta("Provider reflected native-"), new TextDelta("private-"),
            new TextDelta("token in text."), new UsageDelta(new(7, 3)), new CompletedReason("stop")]);
    }

    [Fact]
    public async Task JsonEscapedCredentialInTextIsRejectedBeforeHistory()
    {
        const string key = "native-\"private\\token<value>";
        var encoded = JsonSerializer.Serialize(key)[1..^1];
        await AssertRejected(key, [new TextDelta(encoded[..8]), new TextDelta(encoded[8..]), new CompletedReason("stop")]);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("name")]
    [InlineData("arguments")]
    [InlineData("signature")]
    public async Task SplitToolCredentialIsRejectedBeforeApprovalsDispatchOrHistory(string field)
    {
        var id = field == "id" ? Secret : "call-1";
        var name = field == "name" ? Secret : "create_box";
        var arguments = field == "arguments" ? "{\"note\":\"" + Secret + "\"}" : "{}";
        await AssertRejected(Secret,
        [
            new ToolCallDelta(0, id[..3], name[..3], arguments[..1], field == "signature" ? Secret : null),
            new ToolCallDelta(0, id[3..], name[3..], arguments[1..Math.Min(5, arguments.Length)]),
            new ToolCallDelta(0, ArgumentsJsonDelta: arguments[Math.Min(5, arguments.Length)..]),
            new CompletedReason("tool_calls")
        ]);
    }

    [Theory]
    [InlineData("value")]
    [InlineData("property")]
    [InlineData("nested")]
    public async Task JsonUnicodeEscapesCannotHideCredentialsInToolArguments(string position)
    {
        const string encoded = "\\u006eative-pr\\u0069vate-token";
        var arguments = position switch
        {
            "property" => "{\"" + encoded + "\":\"value\"}",
            "nested" => "{\"rows\":[{\"note\":\"prefix-" + encoded + "-suffix\"}]}",
            _ => "{\"note\":\"" + encoded + "\"}"
        };
        await AssertRejected(Secret, [new ToolCallDelta(0, "call-1", "create_box", arguments[..12]),
            new ToolCallDelta(0, ArgumentsJsonDelta: arguments[12..]), new CompletedReason("tool_calls")]);
    }

    [Fact]
    public async Task JsonEscapedPunctuationInToolArgumentsCannotHideCredentials()
    {
        const string key = "native-\"private\\token<value>";
        var arguments = JsonSerializer.Serialize(new { note = key });
        await AssertRejected(key, [new ToolCallDelta(0, "call-1", "create_box", arguments[..15]),
            new ToolCallDelta(0, ArgumentsJsonDelta: arguments[15..]), new CompletedReason("tool_calls")]);
    }

    [Theory]
    [InlineData("set_design_basis", "{\"note\":\"native-private-token\"}")]
    [InlineData("update_project_plan", "{\"steps\":[{\"id\":\"step-1\",\"title\":\"native-private-token\"}]}")]
    public async Task CredentialsCannotEnterBasisApprovalOrProjectPlan(string name, string arguments)
    {
        await AssertRejected(Secret, [new ToolCallDelta(0, "call-1", name, arguments), new CompletedReason("tool_calls")]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Secret)]
    public async Task OrdinaryResponsesRemainUsableWithOrWithoutCredentials(string? key)
    {
        var provider = new ResponseProvider([new TextDelta("Ready."), new CompletedReason("stop")]);
        var tools = new RecordingTools();
        var secrets = new InMemorySecretStore();
        if (key is not null) await secrets.SetSecretAsync(Endpoint.ProfileId, key);
        var session = new ModelingSession(provider, secrets, tools, new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) => Task.FromResult(true)));
        var result = await session.RunAsync("Hello.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("completed", result.Outcome);
        Assert.Contains(session.History.SelectMany(message => message.Content).OfType<TextPart>(), part => part.Text == "Ready.");
    }

    private static async Task AssertRejected(string key, ChatStreamDelta[] deltas)
    {
        var provider = new ResponseProvider(deltas);
        var tools = new RecordingTools();
        var approvals = new List<ApprovalRequest>();
        var textEvents = new List<string>();
        var messages = new List<ChatMessage>();
        var toolEvents = new List<string>();
        var secrets = new InMemorySecretStore();
        await secrets.SetSecretAsync(Endpoint.ProfileId, key);
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (request, _) =>
        {
            approvals.Add(request);
            return Task.FromResult(true);
        });
        var session = new ModelingSession(provider, secrets, tools, gate);
        var result = await session.RunAsync("Build a box.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false),
            new ModelingSessionEvents
            {
                TextDelta = (_, text) => textEvents.Add(text),
                MessageCommitted = (_, message) => messages.Add(message),
                ToolStarted = (id, name) => toolEvents.Add(id + name),
                ToolCompleted = (id, name, _) => toolEvents.Add(id + name)
            });
        Assert.Equal("failed", result.Outcome);
        Assert.Single(provider.Requests);
        Assert.Empty(textEvents);
        Assert.Empty(approvals);
        Assert.Empty(tools.Calls);
        Assert.Empty(toolEvents);
        Assert.Empty(session.Workflow.Steps);
        Assert.DoesNotContain(session.History, message => message.Role is ChatRole.Assistant or ChatRole.Tool);
        Assert.Contains(session.History.SelectMany(message => message.Content).OfType<TextPart>(),
            part => part.Text == AgentI18n.Text("session.invalidResponse"));
        var captured = JsonSerializer.Serialize(new
        {
            messages = messages.Select(message => new { message.Role, parts = message.Content.Select(part => (object)part) }),
            history = session.History.Select(message => new { message.Role, parts = message.Content.Select(part => (object)part) }),
            provider.Requests, result.Metrics
        });
        Assert.DoesNotContain(key, captured);
        Assert.DoesNotContain(JsonSerializer.Serialize(key)[1..^1], captured);
    }

    private sealed class ResponseProvider(ChatStreamDelta[] deltas) : IModelProvider
    {
        public ProviderKind Kind => ProviderKind.OpenAiCompatible;
        public List<ChatCompletionRequest> Requests { get; } = [];
        public Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ModelDescriptor>>([]);
        public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey,
            ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            if (Requests.Count > 1) throw new InvalidOperationException("Unexpected additional model request.");
            foreach (var delta in deltas)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return delta;
            }
        }
    }

    private sealed class RecordingTools : IToolRegistry
    {
        public List<string> Calls { get; } = [];
        public IReadOnlyList<ToolDescriptor> ListTools() =>
            [new("create_box", "Create exact geometry.", JsonSerializer.SerializeToElement(new { type = "object" }))];
        public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
        {
            Calls.Add(name);
            return Task.FromResult(new ToolCallResult(true, "Created."));
        }
    }
}
