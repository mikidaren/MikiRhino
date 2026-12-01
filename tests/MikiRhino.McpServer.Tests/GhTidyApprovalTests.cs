using System.Text.Json;
using MikiRhino.Agent.Safety;
using MikiRhino.Host.Abstractions;
using MikiRhino.Tools.Grasshopper;
using MikiRhino.Tools.Grasshopper.Engines;

namespace MikiRhino.McpServer.Tests;

public sealed class GhTidyApprovalTests
{
    [Fact]
    public async Task SameDocumentGraphEditWhileApprovalIsOpenRequiresAFreshPlan()
    {
        const string name = "gh_tidy_and_explain";
        var tools = new GraphTools();
        await using var fixture = new McpFixture(registry: tools);
        await fixture.InitializeAsync();
        async Task<JsonElement> Call(object arguments)
        {
            using var response = await fixture.SendAsync(new { jsonrpc = "2.0", id = 5, method = "tools/call",
                @params = new { name, arguments } });
            return (await McpFixture.JsonAsync(response)).GetProperty("result");
        }
        async Task<string> Plan()
        {
            var plan = await Call(new { ghDocumentId = "17", applyLayout = false });
            Assert.False(plan.GetProperty("isError").GetBoolean());
            var receipt = JsonSerializer.Deserialize<JsonElement>(plan.GetProperty("content")[0].GetProperty("text").GetString()!);
            return receipt.GetProperty("revision").GetString()!;
        }
        var approvedRevision = await Plan(); Assert.Empty(fixture.Gate.Requests);
        fixture.Gate.Handler = _ => { tools.Revision = new string('b', 64); return Task.FromResult(true); };
        var rejected = await Call(new { ghDocumentId = "17", applyLayout = true, expectedRevision = approvedRevision });
        Assert.True(rejected.GetProperty("isError").GetBoolean()); Assert.Equal(0, tools.Writes);
        var approval = Assert.Single(fixture.Gate.Requests); Assert.Equal(ApprovalKind.DestructiveChange, approval.Kind);
        Assert.Contains(approvedRevision, approval.Description);
        Assert.True((await Call(new { ghDocumentId = "17", applyLayout = true })).GetProperty("isError").GetBoolean());
        Assert.Equal(0, tools.Writes);
        var result = await Call(new { ghDocumentId = "17", applyLayout = true, expectedRevision = await Plan() });
        Assert.False(result.GetProperty("isError").GetBoolean()); Assert.Equal(1, tools.Writes);
    }

    private sealed class GraphTools : IToolRegistry
    {
        public string Revision { get; set; } = new('a', 64);
        public int Writes { get; private set; }
        public IReadOnlyList<ToolDescriptor> ListTools() => GrasshopperToolDefinitions.ForLocale();
        public Task<ToolCallResult> InvokeAsync(string name, JsonElement arguments, ToolExecutionContext context)
        {
            Assert.Equal(42u, context.DocumentSerial); Assert.Equal("17", arguments.GetProperty("ghDocumentId").GetString());
            if (arguments.GetProperty("applyLayout").GetBoolean())
            {
                GhTidyRevision.Require(arguments, Revision);
                Writes++;
            }
            return Task.FromResult(new ToolCallResult(true, JsonSerializer.Serialize(new { revision = Revision })));
        }
    }
}
