using System.Text;
using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Host.Abstractions;
using MikiRhino.Providers.Contracts;
using MikiRhino.Tools.Project;
using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.Agent.Tests;

public sealed partial class ModelingSessionTests
{
    [Theory]
    [InlineData(ExecutionMode.YoloAutoApprove, 0)]
    [InlineData(ExecutionMode.InteractiveApproval, 1)]
    public async Task ProjectBrainMetadataUsesOrdinaryApprovalWithoutCadBasis(ExecutionMode mode, int expectedApprovals)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var model = Path.Combine(dir.FullName, "a.3dm");
            File.WriteAllText(model, "membership fixture only");
            var init = ProjectBrainStore.Initialize(model, []);
            var tools = new BrainTestTools(model);
            var args = JsonSerializer.Serialize(new { projectId = init.ProjectId, expectedRevision = init.Revision, key = "height",
                kind = "UserRequirement", label = "Height", value = "100", unit = "m", source = "Brief", scope = "project" });
            var provider = new FakeProvider([Call(0, "record", "project_brain_record", args), new CompletedReason("tool_calls")],
                [new TextDelta("Recorded"), new CompletedReason("stop")]);
            var seen = new List<ApprovalRequest>();
            var gate = new SafetyGate(mode, (approval, _) => { seen.Add(approval); return Task.FromResult(true); });
            var session = new ModelingSession(provider, new CountingSecrets(), tools, gate);
            var result = await session.RunAsync("Remember the height limit of 100 m", Endpoint, Snapshot);
            Assert.Equal("completed", result.Outcome);
            Assert.Equal(expectedApprovals, seen.Count);
            Assert.All(seen, x => { Assert.Equal(ApprovalKind.ToolWrite, x.Kind); Assert.False(x.NonBypassable); });
            Assert.Equal("100", Assert.Single(ProjectBrainStore.Query(model)!.Entries).Value);
            Assert.False(session.Workflow.HasModifyingOperations);
            Assert.Contains("100", provider.Requests[^1].SystemPrompt);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task NewSessionAutomaticallyRecoversBoundProjectAndTruncatesOnlyOptionalAssumptions()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var a = Path.Combine(dir.FullName, "a.3dm");
            var b = Path.Combine(dir.FullName, "b.3dm");
            var other = Path.Combine(dir.FullName, "unrelated.3dm");
            foreach (var path in new[] { a, b, other }) File.WriteAllText(path, "membership fixture only");
            var init = ProjectBrainStore.Initialize(a, ["b.3dm"]);
            var required = ProjectBrainStore.Record(a, init.ProjectId, init.Revision,
                new("height", ProjectKnowledgeKind.UserRequirement, "Height limit", "100 m", "m", "Approved brief", false, [])
                { Constraint = new("max_height_m", "<=", 100) });
            var revision = required.Revision;
            for (var i = 0; i < 40; i++)
                revision = ProjectBrainStore.Record(a, init.ProjectId, revision,
                    new("guess" + i, ProjectKnowledgeKind.AiAssumption, "Facade guess", string.Concat(Enumerable.Repeat("facade design option ", 8)).TrimEnd(), "", "Unconfirmed", false, [])).Revision;
            var provider = new FakeProvider([new TextDelta("Ready"), new CompletedReason("stop")]);
            var session = new ModelingSession(provider, new CountingSecrets(), new BrainTestTools(b), Gate([]));
            Assert.Equal("completed", (await session.RunAsync("Facade", Endpoint, Snapshot,
                new ModelingRunOptions(ArchitecturalMode: false))).Outcome);
            var prompt = Assert.IsType<string>(Assert.Single(provider.Requests).SystemPrompt);
            var data = prompt.Split("[PROJECT BRAIN DATA]", StringSplitOptions.None)[^1].Split("[/PROJECT BRAIN DATA]", StringSplitOptions.None)[0];
            var json = data[data.IndexOf('{')..].Trim();
            Assert.InRange(Encoding.UTF8.GetByteCount(json), 1, 8192);
            using var context = JsonDocument.Parse(json);
            Assert.True(context.RootElement.GetProperty("truncated").GetBoolean());
            Assert.Contains("Height limit", json);
            Assert.Contains("UserRequirement", json);
            Assert.Contains("AiAssumption", json);
            Assert.DoesNotContain(session.History.SelectMany(m => m.Content).OfType<TextPart>(), p => p.Text.Contains("Approved brief"));
            var unrelatedProvider = new FakeProvider([new TextDelta("Ready"), new CompletedReason("stop")]);
            var unrelated = new ModelingSession(unrelatedProvider, new CountingSecrets(), new BrainTestTools(other), Gate([]));
            Assert.Equal("completed", (await unrelated.RunAsync("Facade", Endpoint, Snapshot with { DocumentSerial = 43 },
                new ModelingRunOptions(ArchitecturalMode: false))).Outcome);
            Assert.DoesNotContain("[PROJECT BRAIN DATA]", Assert.Single(unrelatedProvider.Requests).SystemPrompt);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task AFailedContractCannotCompleteGeometryRunUntilFreshPassingVerification()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var a = Path.Combine(dir.FullName, "a.3dm"); File.WriteAllText(a, "membership fixture only");
            var init = ProjectBrainStore.Initialize(a, []);
            ProjectBrainStore.Record(a, init.ProjectId, init.Revision,
                new("height", ProjectKnowledgeKind.UserRequirement, "Height", "100", "m", "Brief", false, [])
                { Constraint = new("max_height_m", "<=", 100) });
            var provider = new FakeProvider(
                [Call(0, "write", "create_box", "{}"), Call(1, "read", "inspect_geometry", "{}"),
                    Call(2, "bad", "project_brain_verify", "{\"metrics\":{\"max_height_m\":101}}"), new CompletedReason("tool_calls")],
                [new TextDelta("Premature completion"), new CompletedReason("stop")],
                [Call(0, "repair", "create_box", "{}"), Call(1, "reread", "inspect_geometry", "{}"),
                    Call(2, "good", "project_brain_verify", "{\"metrics\":{\"max_height_m\":99}}"), new CompletedReason("tool_calls")],
                [new TextDelta("Verified"), new CompletedReason("stop")]);
            var visible = new List<string>();
            var session = new ModelingSession(provider, new CountingSecrets(), new BrainTestTools(a),
                new SafetyGate(ExecutionMode.YoloAutoApprove, (_, _) => throw new InvalidOperationException("unexpected prompt")));
            var result = await session.RunAsync("Build and verify", Endpoint, Snapshot,
                new ModelingRunOptions(ArchitecturalMode: false), new ModelingSessionEvents { TextDelta = (_, s) => visible.Add(s) });
            Assert.Equal("completed", result.Outcome);
            Assert.Equal(4, provider.Requests.Count);
            Assert.DoesNotContain("Premature completion", visible);
            Assert.Contains("Verified", visible);
        }
        finally { dir.Delete(true); }
    }

    private sealed class BrainTestTools(string path) : IToolRegistry
    {
        public IReadOnlyList<ToolDescriptor> ListTools() => ProjectAndRenderToolDefinitions.ForLocale()
            .Concat(new FakeTools().ListTools()).ToArray();

        public Task<ToolCallResult> InvokeAsync(string name, JsonElement args, ToolExecutionContext context)
        {
            if (name == "project_brain_query")
            {
                var data = ProjectBrainStore.Query(path, args.GetProperty("query").GetString()!,
                    args.GetProperty("maxEntries").GetInt32(), args.GetProperty("maxBytes").GetInt32());
                return Task.FromResult(new ToolCallResult(true,
                    JsonSerializer.Serialize((object?)data ?? new { available = false }, LinkedContextBudgeter.Json)));
            }
            if (name == "project_brain_record")
            {
                var receipt = ProjectBrainStore.Record(path, args.GetProperty("projectId").GetGuid(), args.GetProperty("expectedRevision").GetInt32(),
                    new("height", ProjectKnowledgeKind.UserRequirement, "Height", "100", "m", "Brief", false, []));
                return Task.FromResult(new ToolCallResult(true, JsonSerializer.Serialize(receipt, LinkedContextBudgeter.Json)));
            }
            if (name == "project_brain_verify")
            {
                var metrics = args.GetProperty("metrics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble(), StringComparer.Ordinal);
                var report = ProjectBrainStore.Verify(path, metrics);
                return Task.FromResult(new ToolCallResult(report.CanAccept, JsonSerializer.Serialize(report, LinkedContextBudgeter.Json)));
            }
            return new FakeTools().InvokeAsync(name, args, context);
        }
    }
}
