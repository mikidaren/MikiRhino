using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Agent.Metering;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Tests;

public sealed partial class ModelingSessionTests
{
    private static readonly DocumentSnapshot Snapshot = new(42, "Model.3dm", "mm", 0.01, "Perspective", 4, 0);
    private static readonly ProviderEndpointConfig Endpoint = new(ProviderKind.OpenAiCompatible, "https://first.example/v1", "model");

    [Fact]
    public async Task MultiTurnSessionApprovesPlansWritesReadsBackAndAggregatesFinalUsageSnapshots()
    {
        var provider = new FakeProvider(
            [new TextDelta("Planning the model."),
             Call(0, "basis", "set_design_basis", "{\"note\":\"Box width 8000 mm; all dimensions in mm.\"}"),
             Call(1, "plan", "update_project_plan", "{\"steps\":[{\"id\":\"build\",\"title\":\"Create exact solid\"},{\"id\":\"verify\",\"title\":\"Inspect validity and dimensions\"}]}"),
             new UsageDelta(new(5, 2)), new UsageDelta(new(10, 3)), new CompletedReason("tool_calls")],
            [new ToolCallDelta(0, "write", "create_box", "{\"width\":", "opaque-signature"),
             new ToolCallDelta(0, ArgumentsJsonDelta: "8000}"), new UsageDelta(new(20, 4, 5)), new CompletedReason("tool_calls")],
            [new TextDelta("Built successfully without inspection."), new CompletedReason("stop")],
            [Call(0, "read", "inspect_geometry", "{}"), new UsageDelta(new(30, 6)), new CompletedReason("tool_calls")],
            [new TextDelta("Verified a closed valid solid with the requested dimensions."), new UsageDelta(new(40, 8, 0)), new CompletedReason("stop")]);
        var secrets = new CountingSecrets();
        var tools = new FakeTools();
        var approvals = new List<ApprovalRequest>();
        var session = new ModelingSession(provider, secrets, tools, Gate(approvals));
        var visibleText = new List<string>();
        var committed = new List<ChatMessage>();
        var statuses = new List<string>();
        ModelingRunMetrics? latest = null;
        var result = await session.RunAsync("Build the box.", Endpoint, Snapshot,
            new ModelingRunOptions(EnablePromptCaching: true), new ModelingSessionEvents
            {
                TextDelta = (_, text) => visibleText.Add(text),
                MessageCommitted = (_, message) => committed.Add(message),
                StatusChanged = statuses.Add,
                MetricsUpdated = value => latest = value,
            });

        Assert.Equal("completed", result.Outcome);
        Assert.False(result.ToolCompletionUnknown);
        Assert.Equal(new[] { "create_box", "inspect_geometry" }, tools.Calls.Select(call => call.Name));
        Assert.All(tools.Calls, call => Assert.Equal(42U, call.Context.DocumentSerial));
        Assert.Equal(new[] { ApprovalKind.DesignBasis, ApprovalKind.ToolWrite }, approvals.Select(item => item.Kind));
        Assert.Equal("Box width 8000 mm; all dimensions in mm.", approvals[0].Description);
        Assert.True(session.Workflow.IsBasisApproved(approvals[0].Description));
        Assert.True(session.Workflow.HasFreshReadback);
        Assert.Equal(5, result.Metrics.ModelCalls);
        Assert.Equal(5, result.Metrics.ModelResponses);
        Assert.Equal(4, result.Metrics.CallsWithUsage);
        Assert.Equal(1, result.Metrics.CallsWithoutUsage);
        Assert.Equal(100, result.Metrics.InputTokens);
        Assert.Equal(21, result.Metrics.OutputTokens);
        Assert.Equal(5, result.Metrics.CachedInputTokens);
        Assert.True(result.Metrics.MessageJsonBytes > 0);
        Assert.True(result.Metrics.ToolSchemaJsonBytes > 0);
        Assert.Equal(1, result.Metrics.ContinuationReminders);
        Assert.Equal(result.Metrics, latest);
        Assert.Contains("completed", statuses);
        Assert.DoesNotContain(visibleText, text => text.Contains("without inspection", StringComparison.Ordinal));
        Assert.DoesNotContain(committed.SelectMany(message => message.Content).OfType<TextPart>(), text => text.Text.Contains("without inspection", StringComparison.Ordinal));
        Assert.Contains(visibleText, text => text.StartsWith("Verified", StringComparison.Ordinal));
        Assert.All(provider.Requests, request =>
        {
            Assert.True(request.EnablePromptCaching);
            Assert.Contains("__rhino_doc__", request.SystemPrompt);
            Assert.Contains("NURBS", request.SystemPrompt);
            Assert.Contains("tolerance", request.SystemPrompt);
            Assert.Contains("Brep", request.SystemPrompt);
            Assert.DoesNotContain(CountingSecrets.Secret, JsonSerializer.Serialize(request));
        });
        var write = Assert.Single(provider.Requests[2].Messages.SelectMany(message => message.Content).OfType<ToolUsePart>(), part => part.Id == "write");
        Assert.Equal("opaque-signature", write.ThoughtSignature);
        var resultContent = Assert.Single(provider.Requests[2].Messages.SelectMany(message => message.Content).OfType<ToolResultPart>(), part => part.ToolCallId == "write");
        using var resultJson = JsonDocument.Parse(resultContent.Content);
        Assert.Equal("op-1", resultJson.RootElement.GetProperty("operationId").GetString());
        Assert.Equal("Exact geometry created.", resultJson.RootElement.GetProperty("content").GetString());
    }

    [Fact]
    public async Task CancellationDuringModifyingToolMarksUnknownAndBalancesEveryPendingToolCall()
    {
        using var cancellation = new CancellationTokenSource();
        var provider = new FakeProvider([Call(0, "write", "create_box", "{}"), Call(1, "later", "inspect_geometry", "{}"), new CompletedReason("tool_calls")]);
        var tools = new FakeTools(async (_, context) =>
        {
            cancellation.Cancel();
            await Task.Delay(Timeout.Infinite, context.CancellationToken);
            return new ToolCallResult(true, "unreachable");
        });
        var session = new ModelingSession(provider, new CountingSecrets(), tools, Gate([]));
        var result = await session.RunAsync("Create a box.", Endpoint, Snapshot,
            new ModelingRunOptions(ArchitecturalMode: false), cancellationToken: cancellation.Token);

        Assert.Equal("cancelled", result.Outcome);
        Assert.True(result.ToolCompletionUnknown);
        Assert.True(session.Workflow.HasUnresolvedFailures);
        Assert.False(session.Workflow.HasFreshReadback);
        Assert.Single(tools.Calls);
        var toolResults = session.History.SelectMany(message => message.Content).OfType<ToolResultPart>().ToArray();
        Assert.Equal(2, toolResults.Length);
        Assert.All(toolResults, item => Assert.True(item.IsError));
        Assert.Equal(new[] { "write", "later" }, toolResults.Select(item => item.ToolCallId));
    }

    [Fact]
    public async Task EndpointSwitchDenialHappensBeforeSecretLookupAndBeforeAnyHistoryTransmission()
    {
        var provider = new FakeProvider([new TextDelta("First response."), new CompletedReason("stop")]);
        var secrets = new CountingSecrets();
        var approvals = new List<ApprovalRequest>();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (request, _) =>
        {
            approvals.Add(request);
            return Task.FromResult(false);
        });
        var session = new ModelingSession(provider, secrets, new FakeTools(), gate);
        await session.RunAsync("Hello.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        var changed = new ProviderEndpointConfig(ProviderKind.OpenAiCompatible, "https://second.example/custom", "model");
        var result = await session.RunAsync("Continue.", changed, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));

        Assert.Equal("declined", result.Outcome);
        Assert.Equal(1, secrets.Reads);
        Assert.Single(provider.Requests);
        Assert.Equal(ApprovalKind.EndpointSwitch, Assert.Single(approvals).Kind);
        Assert.Contains("second.example", approvals[0].Description);
        Assert.Contains("/custom", approvals[0].Description);
        Assert.Equal(0, result.Metrics.ModelCalls);
    }

    [Fact]
    public async Task ApprovedProviderSwitchUsesResolverWithoutDroppingConversationHistory()
    {
        var first = new FakeProvider([new TextDelta("Prior answer."), new CompletedReason("stop")]);
        var second = new FakeProvider([new TextDelta("Continuation."), new CompletedReason("end_turn")]) { Kind = ProviderKind.Anthropic };
        var approvals = new List<ApprovalRequest>();
        var resolved = new List<ProviderKind>();
        var session = new ModelingSession(kind => { resolved.Add(kind); return kind == ProviderKind.Anthropic ? second : first; },
            new CountingSecrets(), new FakeTools(), Gate(approvals));
        await session.RunAsync("Original request.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        var changed = new ProviderEndpointConfig(ProviderKind.Anthropic, "https://anthropic.example", "model");
        var result = await session.RunAsync("Continue here.", changed, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));

        Assert.Equal("completed", result.Outcome);
        Assert.Equal(new[] { ProviderKind.OpenAiCompatible, ProviderKind.Anthropic }, resolved);
        Assert.Equal(ApprovalKind.EndpointSwitch, Assert.Single(approvals).Kind);
        Assert.Contains(Assert.Single(second.Requests).Messages.SelectMany(message => message.Content).OfType<TextPart>(), item => item.Text == "Original request.");
    }

    [Fact]
    public async Task FailedSecretRetrievalDoesNotReleaseHistoryFromItsEndpointConsentBoundary()
    {
        var provider = new FakeProvider();
        var secrets = new CountingSecrets { FailFirstRead = true };
        var approvals = new List<ApprovalRequest>();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (request, _) => { approvals.Add(request); return Task.FromResult(false); });
        var session = new ModelingSession(provider, secrets, new FakeTools(), gate);
        var first = await session.RunAsync("Private unsent history.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("failed", first.Outcome);
        Assert.Empty(provider.Requests);
        var changed = new ProviderEndpointConfig(ProviderKind.OpenAiCompatible, "https://second.example", "model");
        var second = await session.RunAsync("Continue.", changed, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("declined", second.Outcome);
        Assert.Equal(1, secrets.Reads);
        Assert.Empty(provider.Requests);
        Assert.Equal(ApprovalKind.EndpointSwitch, Assert.Single(approvals).Kind);
    }

    [Theory]
    [InlineData("length")]
    [InlineData("content_filter")]
    [InlineData("max_tokens")]
    [InlineData("MAX_TOKENS")]
    [InlineData("SAFETY")]
    public async Task TruncatedOrBlockedResponsesNeverExecuteEvenSyntacticallyValidPendingTools(string reason)
    {
        var provider = new FakeProvider([Call(0, "write", "create_box", "{}"), new CompletedReason(reason)]);
        var tools = new FakeTools();
        var session = new ModelingSession(provider, new CountingSecrets(), tools, Gate([]));
        var result = await session.RunAsync("Create a box.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("failed", result.Outcome);
        Assert.Empty(tools.Calls);
        Assert.Empty(session.History.SelectMany(message => message.Content).OfType<ToolUsePart>());
    }

    [Fact]
    public async Task MissingBasisAndPlanCannotReachGeometryEvenUnderYolo()
    {
        var provider = new FakeProvider([Call(0, "write", "create_box", "{}"), new CompletedReason("tool_calls")],
            [new TextDelta("Finished without a basis."), new CompletedReason("stop")]);
        var tools = new FakeTools();
        var visible = new List<string>();
        var session = new ModelingSession(provider, new CountingSecrets(), tools, new SafetyGate(ExecutionMode.YoloAutoApprove, (_, _) => Task.FromResult(true)));
        var result = await session.RunAsync("Build an architectural box.", Endpoint, Snapshot, new ModelingRunOptions(MaxModelCalls: 2),
            new ModelingSessionEvents { TextDelta = (_, text) => visible.Add(text) });
        Assert.Equal("limitReached", result.Outcome);
        Assert.Empty(tools.Calls);
        Assert.DoesNotContain(visible, text => text.Contains("Finished without", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InteractiveModeCanDeclineDestructiveApproval()
    {
        var provider = new FakeProvider([Call(0, "delete", "delete_object", "{\"objectId\":\"5855b515-ea80-4308-b10d-4f501881170a\"}"), new CompletedReason("tool_calls")]);
        var tools = new FakeTools();
        var approvals = new List<ApprovalRequest>();
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (request, _) => { approvals.Add(request); return Task.FromResult(false); });
        var session = new ModelingSession(provider, new CountingSecrets(), tools, gate);
        var result = await session.RunAsync("Delete it.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("declined", result.Outcome);
        Assert.Equal(ApprovalKind.DestructiveChange, Assert.Single(approvals).Kind);
        Assert.Contains("delete_object", approvals[0].Description);
        Assert.Contains("5855b515-ea80-4308-b10d-4f501881170a", approvals[0].Description);
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task IfcExportRequiresExactApprovalAndPreservesGeometryReadback(bool approve, bool fail)
    {
        const string arguments = """{"path":"/example/building.ifc","overwrite":true}""";
        var provider = new FakeProvider([Call(0, "export", "openbim_export_ifc", arguments), new CompletedReason("tool_calls")],
            [new TextDelta("Done."), new CompletedReason("stop")]);
        var tools = new FakeTools((_, _) => fail ? throw new IOException("fixture failure") : Task.FromResult(new ToolCallResult(true, "{}")));
        var approvals = new List<ApprovalRequest>();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (request, _) =>
        {
            approvals.Add(request);
            return Task.FromResult(approve);
        });
        var workflow = new ProjectWorkflow();
        workflow.RecordOperation("inspect_geometry", true, true);
        var session = new ModelingSession(provider, new CountingSecrets(), tools, gate, workflow);
        await session.RunAsync("Export the project.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: true));
        Assert.Equal(ApprovalKind.DestructiveChange, Assert.Single(approvals).Kind);
        Assert.Contains(arguments, approvals[0].Description);
        Assert.Equal(approve ? 1 : 0, tools.Calls.Count);
        Assert.True(workflow.HasFreshReadback);
        Assert.False(workflow.HasModifyingOperations);
        Assert.False(workflow.HasUnresolvedFailures);
        Assert.False(session.ToolCompletionUnknown);
    }

    [Fact]
    public async Task ApprovalCannotConfirmABasisChangedWhileAwaitingTheUser()
    {
        var workflow = new ProjectWorkflow();
        var provider = new FakeProvider([Call(0, "basis", "set_design_basis", "{\"note\":\"Original dimensions.\"}"), new CompletedReason("tool_calls")]);
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (_, _) =>
        {
            workflow.SetDesignBasis("Changed dimensions.", "mm");
            return Task.FromResult(true);
        });
        var session = new ModelingSession(provider, new CountingSecrets(), new FakeTools(), gate, workflow);
        var result = await session.RunAsync("Plan a box.", Endpoint, Snapshot, new ModelingRunOptions(MaxModelCalls: 1));
        Assert.False(workflow.BasisConfirmed);
        Assert.False(workflow.IsBasisApproved("Changed dimensions."));
        Assert.NotEqual("completed", result.Outcome);
    }

    [Fact]
    public async Task WriteApprovalCannotAuthorizeAChangedBasisOrPlan()
    {
        var workflow = new ProjectWorkflow();
        workflow.BeginRun("mm");
        workflow.SetDesignBasis("Approved exact dimensions.", "mm");
        workflow.RecordBasisApproval("Approved exact dimensions.");
        workflow.UpdatePlan([new("build", "Build the approved design.")]);
        var provider = new FakeProvider([Call(0, "write", "create_box", "{}"), new CompletedReason("tool_calls")]);
        var tools = new FakeTools();
        var gate = new SafetyGate(ExecutionMode.InteractiveApproval, (request, _) =>
        {
            Assert.Equal(ApprovalKind.ToolWrite, request.Kind);
            workflow.SetDesignBasis("Different dimensions.", "mm");
            workflow.RecordBasisApproval("Different dimensions.");
            return Task.FromResult(true);
        });
        var session = new ModelingSession(provider, new CountingSecrets(), tools, gate, workflow);
        var result = await session.RunAsync("Build the approved design.", Endpoint, Snapshot, new ModelingRunOptions(MaxModelCalls: 1));
        Assert.Empty(tools.Calls);
        Assert.NotEqual("completed", result.Outcome);
    }

    [Fact]
    public async Task ApprovalRecordsAndViewportImagesNeverInterruptPendingToolResultMessages()
    {
        var provider = new FakeProvider(
            [Call(0, "write", "create_box", "{}"), Call(1, "read", "inspect_geometry", "{}"), new CompletedReason("tool_calls")],
            [new TextDelta("Verified."), new CompletedReason("stop")]);
        var tools = new FakeTools((_, _) => Task.FromResult(new ToolCallResult(true, "Tool diagnostics preserved.", "cG5n")));
        var session = new ModelingSession(provider, new CountingSecrets(), tools, Gate([]));
        var result = await session.RunAsync("Build.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("completed", result.Outcome);
        var messages = provider.Requests[1].Messages;
        var assistant = Enumerable.Range(0, messages.Count).Single(index => messages[index].Content.OfType<ToolUsePart>().Any());
        Assert.Equal(ChatRole.Tool, messages[assistant + 1].Role);
        Assert.Equal(ChatRole.Tool, messages[assistant + 2].Role);
        var write = Assert.Single(messages[assistant + 1].Content.OfType<ToolResultPart>());
        Assert.Contains("Approval", write.Content);
        Assert.Contains("Tool diagnostics preserved.", write.Content);
        Assert.Contains(messages.Skip(assistant + 3).SelectMany(message => message.Content), part => part is ImageDataPart);
    }

    [Fact]
    public async Task MissingReadbackStopsAtBoundedCallLimitWithoutPublishingUnverifiedSuccess()
    {
        var provider = new FakeProvider([Call(0, "write", "create_box", "{}"), new CompletedReason("tool_calls")],
            [new TextDelta("The model is complete."), new CompletedReason("stop")]);
        var visible = new List<string>();
        var session = new ModelingSession(provider, new CountingSecrets(), new FakeTools(), Gate([]));
        var result = await session.RunAsync("Build.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false, MaxModelCalls: 2),
            new ModelingSessionEvents { TextDelta = (_, text) => visible.Add(text) });
        Assert.Equal("limitReached", result.Outcome);
        Assert.False(session.Workflow.HasFreshReadback);
        Assert.DoesNotContain("The model is complete.", visible);
        Assert.Equal(2, result.Metrics.ModelCalls);
    }

    [Fact]
    public async Task TextAccompanyingAWriteIsWithheldBeforeApprovalAndVerification()
    {
        var provider = new FakeProvider(
            [new TextDelta("Created the solid before approval."), Call(0, "write", "create_box", "{}"), new CompletedReason("tool_calls")],
            [Call(0, "read", "inspect_geometry", "{}"), new CompletedReason("tool_calls")],
            [new TextDelta("Verified "), new TextDelta("the solid."), new CompletedReason("stop")]);
        var visible = new List<string>();
        var committed = new List<ChatMessage>();
        var session = new ModelingSession(provider, new CountingSecrets(), new FakeTools(), Gate([]));
        var result = await session.RunAsync("Build.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false),
            new ModelingSessionEvents { TextDelta = (_, text) => visible.Add(text), MessageCommitted = (_, message) => committed.Add(message) });
        Assert.Equal("completed", result.Outcome);
        Assert.Equal(new[] { "Verified ", "the solid." }, visible);
        Assert.DoesNotContain(committed.SelectMany(message => message.Content).OfType<TextPart>(), part => part.Text.Contains("before approval", StringComparison.Ordinal));
        Assert.Contains(session.History.SelectMany(message => message.Content).OfType<TextPart>(), part => part.Text.Contains("before approval", StringComparison.Ordinal));
        Assert.NotNull(result.Metrics.FirstTextMs);
    }

    [Fact]
    public async Task ProviderFailureIsSanitizedAndPartialObservedUsageIsPreserved()
    {
        var provider = new FakeProvider([new UsageDelta(new(7)), new CompletedReason("stop")]) { ThrowAfterDeltas = true };
        var session = new ModelingSession(provider, new CountingSecrets(), new FakeTools(), Gate([]));
        var result = await session.RunAsync("Hello.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("failed", result.Outcome);
        Assert.Equal(7, result.Metrics.InputTokens);
        Assert.Equal(1, result.Metrics.CallsWithUsage);
        Assert.Equal(0, result.Metrics.ModelResponses);
        Assert.DoesNotContain(CountingSecrets.Secret, string.Join('\n', session.History.SelectMany(message => message.Content).OfType<TextPart>().Select(part => part.Text)));
    }

    [Fact]
    public async Task DocumentSwitchRequiresANewChatAndConcurrentRunIsRejected()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProvider([Call(0, "write", "create_box", "{}"), new CompletedReason("tool_calls")],
            [Call(0, "read", "inspect_geometry", "{}"), new CompletedReason("tool_calls")], [new TextDelta("Verified."), new CompletedReason("stop")]);
        var tools = new FakeTools(async (_, _) => { entered.TrySetResult(); await resume.Task; return new ToolCallResult(true, "Done."); });
        var session = new ModelingSession(provider, new CountingSecrets(), tools, Gate([]));
        var running = session.RunAsync("Build.", Endpoint, Snapshot, new ModelingRunOptions(ArchitecturalMode: false));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => session.RunAsync("Concurrent.", Endpoint, Snapshot));
        Assert.Equal("session.busy", exception.Data["i18nKey"]);
        resume.TrySetResult();
        await running;
        var result = await session.RunAsync("Other document.", Endpoint, Snapshot with { DocumentSerial = 99 }, new ModelingRunOptions(ArchitecturalMode: false));
        Assert.Equal("failed", result.Outcome);
        Assert.Equal(3, provider.Requests.Count);
        session.Clear();
        Assert.Empty(session.History);
        Assert.False(session.ToolCompletionUnknown);
    }

    private static ToolCallDelta Call(int index, string id, string name, string json) => new(index, id, name, json);
    private static SafetyGate Gate(List<ApprovalRequest> requests) => new(ExecutionMode.InteractiveApproval, (request, _) =>
    {
        requests.Add(request);
        return Task.FromResult(true);
    });

    private sealed class CountingSecrets : ISecretStore
    {
        internal const string Secret = "private-api-key-sentinel";
        internal int Reads { get; private set; }
        internal bool FailFirstRead { get; init; }
        public Task<string?> GetSecretAsync(string profileKey, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Reads++;
            if (FailFirstRead && Reads == 1) throw new InvalidOperationException("Secret storage unavailable.");
            return Task.FromResult<string?>(Secret);
        }
        public Task SetSecretAsync(string profileKey, string secret, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteSecretAsync(string profileKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeProvider(params ChatStreamDelta[][] responses) : IModelProvider
    {
        public ProviderKind Kind { get; init; } = ProviderKind.OpenAiCompatible;
        public bool ThrowAfterDeltas { get; init; }
        public List<ChatCompletionRequest> Requests { get; } = [];
        public Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ModelDescriptor>>([]);
        public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey, ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Assert.Equal(CountingSecrets.Secret, apiKey);
            var index = Requests.Count;
            Requests.Add(request);
            Assert.True(index < responses.Length, "The session made an unexpected model call.");
            foreach (var delta in responses[index])
            {
                cancellationToken.ThrowIfCancellationRequested();
                await Task.Yield();
                yield return delta;
            }
            if (ThrowAfterDeltas) throw new InvalidOperationException(CountingSecrets.Secret);
        }
    }

    private sealed class FakeTools(Func<string, ToolExecutionContext, Task<ToolCallResult>>? invoke = null) : IToolRegistry
    {
        public List<(string Name, JsonElement Arguments, ToolExecutionContext Context)> Calls { get; } = [];
        public IReadOnlyList<ToolDescriptor> ListTools() =>
        [
            new("create_box", "Create exact geometry.", JsonSerializer.SerializeToElement(new { type = "object" })),
            new("inspect_geometry", "Inspect exact geometry.", JsonSerializer.SerializeToElement(new { type = "object" }), ReadOnly: true),
            new("openbim_export_ifc", "Export file.", JsonSerializer.SerializeToElement(new { type = "object" }), ReadOnly: true, Destructive: true),
            new("delete_object", "Delete geometry.", JsonSerializer.SerializeToElement(new { type = "object" }), Destructive: true),
        ];
        public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
        {
            Calls.Add((name, arguments.Clone(), context));
            return invoke?.Invoke(name, context) ?? Task.FromResult(new ToolCallResult(true,
                name == "create_box" ? "Exact geometry created." : "Valid closed solid; dimensions verified.",
                CreatedIds: name == "create_box" ? [Guid.Parse("5855b515-ea80-4308-b10d-4f501881170a")] : []));
        }
    }
}
