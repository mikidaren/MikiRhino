using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Project;
using MikiRhino.Tools.Project.Engines;
using MikiRhino.Tools.Project.Models;

namespace MikiRhino.McpServer.Tests;

public sealed class ProjectBrainApprovalTests
{
    [Theory]
    [InlineData(ExecutionMode.YoloAutoApprove, 0)]
    [InlineData(ExecutionMode.InteractiveApproval, 1)]
    public async Task NativeMcpMetadataWriteFollowsActiveModeAndVerificationNeverPrompts(ExecutionMode mode, int expectedPrompts)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "a.3dm");
            File.WriteAllText(path, "membership fixture only");
            var initial = ProjectBrainStore.Initialize(path, []);
            var approvals = new List<ApprovalRequest>();
            await using var fixture = new McpFixture(new McpServerOptions { RequireApprovalForWrites = false },
                _ => new SafetyGate(mode, (approval, _) => { approvals.Add(approval); return Task.FromResult(true); }),
                new BrainTools(path));
            await fixture.InitializeAsync();
            async Task<JsonElement> Invoke(string name, object arguments)
            {
                using var response = await fixture.SendAsync(new { jsonrpc = "2.0", id = 5, method = "tools/call", @params = new { name, arguments } });
                return (await McpFixture.JsonAsync(response)).GetProperty("result");
            }
            var receipt = await Invoke("project_brain_record", new { projectId = initial.ProjectId, expectedRevision = initial.Revision,
                key = "height", kind = "UserRequirement", label = "Height", value = "100", unit = "m", source = "Brief", scope = "project",
                constraint = new { metric = "max_height_m", op = "<=", threshold = 100 } });
            Assert.False(receipt.GetProperty("isError").GetBoolean());
            Assert.Equal(expectedPrompts, approvals.Count);
            Assert.All(approvals, approval => Assert.False(approval.NonBypassable));
            var result = await Invoke("project_brain_verify", new { metrics = new { max_height_m = 101 } });
            Assert.True(result.GetProperty("isError").GetBoolean());
            using var payload = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
            Assert.Equal("FAIL", payload.RootElement.GetProperty("status").GetString());
            Assert.Equal(expectedPrompts, approvals.Count);
        }
        finally { dir.Delete(true); }
    }

    private sealed class BrainTools(string path) : IToolRegistry
    {
        public IReadOnlyList<ToolDescriptor> ListTools() => ProjectAndRenderToolDefinitions.ForLocale();
        public Task<ToolCallResult> InvokeAsync(string name, JsonElement args, ToolExecutionContext context)
        {
            Assert.Equal(42u, context.DocumentSerial);
            if (name == "project_brain_record")
            {
                var write = ProjectBrainStore.Record(path, args.GetProperty("projectId").GetGuid(),
                    args.GetProperty("expectedRevision").GetInt32(), new("height", ProjectKnowledgeKind.UserRequirement,
                        "Height", "100", "m", "Brief", false, []) { Constraint = new("max_height_m", "<=", 100) });
                return Task.FromResult(new ToolCallResult(true, JsonSerializer.Serialize(write, LinkedContextBudgeter.Json)));
            }
            var metrics = args.GetProperty("metrics").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetDouble(), StringComparer.Ordinal);
            var report = ProjectBrainStore.Verify(path, metrics);
            return Task.FromResult(new ToolCallResult(report.CanAccept, JsonSerializer.Serialize(report, LinkedContextBudgeter.Json)));
        }
    }
}
