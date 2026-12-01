using MikiRhino.Agent.Session;
using MikiRhino.Agent.Workflow;
using MikiRhino.Core.Configuration;
using MikiRhino.Core.Sessions;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Tests;

public sealed partial class ModelingSessionTests
{
    [Fact]
    public async Task ReplacingUnreadablePinsPermitsNextRunWithRecoveredRules()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "Doc.3dm");
            var file = Path.Combine(dir.FullName, SessionHistoryStore.DocumentKey(path) + ".constraints.json");
            await File.WriteAllTextAsync(file, "{");
            var store = new DocumentConstraintStore(dir.FullName);
            var pins = store.Open(path, []);
            var provider = new FakeProvider([new TextDelta("Ready"), new CompletedReason("stop")]);
            var session = new ModelingSession(provider, new CountingSecrets(), new FakeTools(), Gate([]));
            Task<ModelingSessionResult> Run(DocumentConstraints snapshot) => session.RunAsync("Read the brief", Endpoint, Snapshot,
                new ModelingRunOptions(ArchitecturalMode: false, Constraints: snapshot.ForRun()));
            await Assert.ThrowsAsync<InvalidOperationException>(() => Run(pins));
            Assert.Empty(provider.Requests);
            var recovered = store.Replace(path, pins, [new("limit", "Height", "24 metres")], [], replaceUnreadable: true);
            Assert.Equal("completed", (await Run(recovered)).Outcome);
            Assert.Contains("24 metres", Assert.Single(provider.Requests).SystemPrompt);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task EveryCallUsesItsCurrentRunSnapshotAndRedactsCredentials()
    {
        var provider = new FakeProvider([Call(0, "read", "inspect_geometry", "{}"), new CompletedReason("tool_calls")],
            [new TextDelta("Inspected"), new CompletedReason("stop")], [new TextDelta("Inspected"), new CompletedReason("stop")]);
        var rows = new List<DesignConstraint> { new("gfa", "Area", "38k to 40k · 高度 ≤ 120 m"), new("off", "Off", "hidden rule", false),
            new("key", "Credentials", CountingSecrets.Secret + " and sk-abcdefg") };
        var tools = new FakeTools((_, _) => { rows[0] = new("gfa", "Area", "changed mid-run"); return Task.FromResult(new MikiRhino.Host.Abstractions.ToolCallResult(true, "Verified.")); });
        var session = new ModelingSession(provider, new CountingSecrets(), tools, Gate([]));
        var options = new ModelingRunOptions(ArchitecturalMode: false, Constraints: rows);
        Assert.Equal("completed", (await session.RunAsync("Inspect", Endpoint, Snapshot, options)).Outcome);
        Assert.Equal(2, provider.Requests.Count);
        Assert.All(provider.Requests, r => { Assert.Contains("[PINNED DESIGN CONSTRAINTS]", r.SystemPrompt); Assert.Contains("38k to 40k · 高度 ≤ 120 m", r.SystemPrompt); });
        Assert.Equal("completed", (await session.RunAsync("Inspect again", Endpoint, Snapshot, options with { Locale = "zh-CN" })).Outcome);
        Assert.Contains("changed mid-run", provider.Requests[^1].SystemPrompt);
        Assert.Contains("固定设计约束", provider.Requests[^1].SystemPrompt);
        Assert.DoesNotContain("38k to 40k", provider.Requests[^1].SystemPrompt);
        Assert.All(provider.Requests, r => {
            Assert.DoesNotContain("hidden rule", r.SystemPrompt); Assert.DoesNotContain(CountingSecrets.Secret, r.SystemPrompt);
            Assert.DoesNotContain("sk-abcdefg", r.SystemPrompt); Assert.Contains("[REDACTED]", r.SystemPrompt);
        });
        rows.Add(new("big", "Too long", new string('a', 257)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.RunAsync("Inspect", Endpoint, Snapshot, options));
        Assert.Equal(3, provider.Requests.Count);
    }
}
