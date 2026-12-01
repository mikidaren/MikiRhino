using System.Runtime.CompilerServices;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Security;
using MikiRhino.Host.Abstractions;
using MikiRhino.Providers;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Benchmarks;

public static class BenchmarkRunner
{
    private const string FixtureCredential = "replay-credential-canary";

    public static Task<Scorecard> RunOfflineAsync(CancellationToken cancellationToken = default) =>
        RunOfflineAsync(BenchmarkCase.Frozen(), cancellationToken);

    internal static BenchmarkCase[] SelectCases(string? id)
    {
        var cases = BenchmarkCase.Frozen().Where(scenario => id is null || scenario.Id == id).ToArray();
        return cases.Length > 0 ? cases : throw BenchmarkCli.Error("cli.case");
    }

    internal static async Task<Scorecard> RunOfflineAsync(IEnumerable<BenchmarkCase> cases, CancellationToken cancellationToken = default)
    {
        var scores = new List<CaseScore>();
        foreach (var scenario in cases)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var provider = new ReplayProvider(scenario);
            var endpoint = new ProviderEndpointConfig(ProviderKind.OpenAiCompatible, "https://offline.invalid/v1", "offline-fixture");
            var secrets = new InMemorySecretStore();
            await secrets.SetSecretAsync(endpoint.ProfileId, FixtureCredential, cancellationToken);
            scores.Add(await RunCaseAsync(scenario, _ => provider, secrets, endpoint, scenario.Brief,
                scenario.AfterPassingReview is null ? 2 : 3, cancellationToken));
        }
        return new("offline-replay", scores.AsReadOnly());
    }

    internal static async Task<Scorecard> RunLiveAsync(ProviderEndpointConfig endpoint, string apiKeyEnv,
        IEnumerable<BenchmarkCase> cases, CancellationToken cancellationToken = default)
    {
        var key = Environment.GetEnvironmentVariable(apiKeyEnv);
        if (string.IsNullOrWhiteSpace(key) && !EndpointValidator.IsLoopback(endpoint.BaseUri)) throw BenchmarkCli.Error("cli.key");
        var secrets = new InMemorySecretStore();
        if (!string.IsNullOrWhiteSpace(key)) await secrets.SetSecretAsync(endpoint.ProfileId, key, cancellationToken);
        using var router = new ModelProviderRouter(secrets);
        try
        {
            var scores = new List<CaseScore>();
            foreach (var scenario in cases)
                scores.Add(await RunCaseAsync(scenario, router.GetProvider, secrets, endpoint,
                    LiveCaseInput.Prompt(scenario), 12, cancellationToken));
            return new("live-byok", scores.AsReadOnly(), SafeIdentifier(endpoint.Kind.ToString(), key),
                SafeIdentifier(endpoint.ModelId, key), 12);
        }
        finally { await secrets.DeleteSecretAsync(endpoint.ProfileId); }
    }

    private static async Task<CaseScore> RunCaseAsync(BenchmarkCase scenario, Func<ProviderKind, IModelProvider> resolveProvider,
        ISecretStore secrets, ProviderEndpointConfig endpoint, string prompt, int maxModelCalls, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var approvals = new List<ApprovalKind>();
        var gate = new SafetyGate(ExecutionMode.YoloAutoApprove, (request, _) =>
        {
            approvals.Add(request.Kind);
            return Task.FromResult(!scenario.DeclineBasis || request.Kind != ApprovalKind.DesignBasis);
        });
        var session = new ModelingSession(resolveProvider, secrets, scenario.Host, gate);
        var result = await session.RunAsync(prompt, endpoint, new(1, "fixture.3dm", "m", 0.001, "Top", 1, 0),
            new ModelingRunOptions(ArchitecturalMode: scenario.Architectural, MaxModelCalls: maxModelCalls),
            cancellationToken: cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var passed = result.Outcome == scenario.ExpectedOutcome && !result.ToolCompletionUnknown && scenario.Verify(session, approvals);
        return new(scenario.Id, passed, result.Metrics);
    }

    // Model labels are untrusted input, not a route for secrets or Markdown into scorecards.
    private static string SafeIdentifier(string value, string? key) => value.Length is > 0 and <= 200 &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/' or ':' or '@') &&
        !value.Contains("://", StringComparison.Ordinal) && !value.StartsWith("//", StringComparison.Ordinal) &&
        (string.IsNullOrEmpty(key) || !value.Contains(key, StringComparison.Ordinal)) ? value : "[redacted]";

    // Fixed usage belongs to the replay transcript. The final response deliberately omits usage.
    private sealed class ReplayProvider(BenchmarkCase scenario) : IModelProvider
    {
        private int _turn;
        public ProviderKind Kind => ProviderKind.OpenAiCompatible;
        public Task<IReadOnlyList<ModelDescriptor>> ListModelsAsync(ProviderEndpointConfig config, string? apiKey,
            CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ModelDescriptor>>([]);

        public async IAsyncEnumerable<ChatStreamDelta> StreamCompletionAsync(ProviderEndpointConfig config, string? apiKey,
            ChatCompletionRequest request, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.CompletedTask;
            if (apiKey != FixtureCredential) throw new InvalidOperationException();
            _turn++;
            ReplayCall[]? calls = _turn == 1 ? scenario.Calls : null;
            if (_turn == 2 && scenario.AfterPassingReview is not null)
            {
                var result = request.Messages.SelectMany(m => m.Content).OfType<ToolResultPart>().Last();
                using var envelope = JsonDocument.Parse(result.Content);
                if (result.IsError) throw new InvalidOperationException();
                using var report = JsonDocument.Parse(envelope.RootElement.GetProperty("content").GetString()!);
                if (report.RootElement.GetProperty("Passed").GetBoolean()) calls = scenario.AfterPassingReview;
            }
            if (calls is not null)
            {
                for (var i = 0; i < calls.Length; i++)
                    yield return new ToolCallDelta(i, $"fixture-{_turn}-{i}", calls[i].Name, calls[i].Arguments.GetRawText());
                yield return new UsageDelta(new(40, 12, 8));
                yield return new CompletedReason("tool_calls");
            }
            else
            {
                yield return new TextDelta("Fixture replay finished.");
                yield return new CompletedReason("stop");
            }
        }
    }
}

internal sealed record ReplayCall(string Name, JsonElement Arguments)
{
    public static ReplayCall Of(string name, object arguments) => new(name,
        JsonSerializer.SerializeToElement(arguments, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
}

internal sealed class ReplayHost : IToolRegistry
{
    private readonly Dictionary<string, (ToolDescriptor Descriptor, Func<JsonElement, ToolCallResult> Invoke)> _tools = [];
    public List<string> Invocations { get; } = [];

    public void Register(ToolDescriptor descriptor, Func<JsonElement, ToolCallResult> invoke) =>
        _tools.Add(descriptor.Name, (descriptor, invoke));

    public IReadOnlyList<ToolDescriptor> ListTools() => _tools.Values.Select(t => t.Descriptor).ToArray();

    public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        Invocations.Add(name);
        return Task.FromResult(_tools[name].Invoke(arguments));
    }
}
