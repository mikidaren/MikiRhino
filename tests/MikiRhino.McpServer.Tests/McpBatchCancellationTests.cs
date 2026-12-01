using System.Net;
using MikiRhino.Host.Abstractions;

namespace MikiRhino.McpServer.Tests;

public sealed class McpBatchCancellationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SameBatchCancellationNotificationsDoNotWaitBehindBlockedTools(bool cancelFirst)
    {
        await using var fixture = new McpFixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<ToolCallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Tools.Handler = token => { entered.TrySetResult(); return finish.Task.WaitAsync(token); };
        await fixture.InitializeAsync();
        var messages = new List<object> { McpFixture.Call("read", "first"), McpFixture.Call("write", "later"), McpFixture.Cancel("later") };
        if (cancelFirst) messages.Add(McpFixture.Cancel("first"));
        var batch = fixture.SendAsync(messages);
        try
        {
            if (!cancelFirst)
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
                finish.TrySetResult(new(true, "first finished"));
            }
            using var response = await batch.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(cancelFirst ? HttpStatusCode.Accepted : HttpStatusCode.OK, response.StatusCode);
            if (cancelFirst) Assert.Equal("", await response.Content.ReadAsStringAsync());
            else Assert.Equal("first", Assert.Single((await McpFixture.JsonAsync(response)).EnumerateArray()).GetProperty("id").GetString());
            Assert.Equal(cancelFirst ? 0 : 1, fixture.Tools.Calls.Count);
            Assert.Empty(fixture.Gate.Requests);
        }
        finally { finish.TrySetResult(new(true, "first finished")); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedBatchCancellationPreventsApprovalAndInvocationAndReleasesIds(bool cancelFirst)
    {
        await using var fixture = new McpFixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<ToolCallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Tools.Handler = token => { entered.TrySetResult(); return finish.Task.WaitAsync(token); };
        await fixture.InitializeAsync();
        var batch = fixture.SendAsync(new[] { McpFixture.Call("read", "first"), McpFixture.Call("write", "later") });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try
        {
            using var cancel = await fixture.SendAsync(McpFixture.Cancel("later"));
            Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);
            if (cancelFirst)
            {
                using var cancelActive = await fixture.SendAsync(McpFixture.Cancel("first"));
                Assert.Equal(HttpStatusCode.Accepted, cancelActive.StatusCode);
            }
        }
        finally { finish.TrySetResult(new(true, "first finished")); }
        using var response = await batch;
        Assert.Equal(cancelFirst ? HttpStatusCode.Accepted : HttpStatusCode.OK, response.StatusCode);
        if (cancelFirst) Assert.Equal("", await response.Content.ReadAsStringAsync());
        else
        {
            var replies = await McpFixture.JsonAsync(response);
            Assert.Equal("first", Assert.Single(replies.EnumerateArray()).GetProperty("id").GetString());
        }
        Assert.Equal("read", Assert.Single(fixture.Tools.Calls).Name);
        Assert.Empty(fixture.Gate.Requests);
        foreach (var id in new[] { "first", "later" })
        {
            using var ping = await fixture.SendAsync(new { jsonrpc = "2.0", id, method = "ping" });
            Assert.True((await McpFixture.JsonAsync(ping)).TryGetProperty("result", out _));
        }
    }

    [Fact]
    public async Task DuplicatePostCannotReplaceOrRemoveQueuedBatchCancellation()
    {
        await using var fixture = new McpFixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<ToolCallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Tools.Handler = token => { entered.TrySetResult(); return finish.Task.WaitAsync(token); };
        await fixture.InitializeAsync();
        var batch = fixture.SendAsync(new[] { McpFixture.Call("read", "first"), McpFixture.Call("write", "later") });
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(2));
        try
        {
            using var duplicate = await fixture.SendAsync(new { jsonrpc = "2.0", id = "later", method = "ping" });
            var reply = await McpFixture.JsonAsync(duplicate);
            using var cancel = await fixture.SendAsync(McpFixture.Cancel("later"));
            Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);
            Assert.Equal(-32600, reply.GetProperty("error").GetProperty("code").GetInt32());
        }
        finally { finish.TrySetResult(new(true, "first finished")); }
        using var response = await batch;
        Assert.Single((await McpFixture.JsonAsync(response)).EnumerateArray());
        Assert.Equal("read", Assert.Single(fixture.Tools.Calls).Name);
        Assert.Empty(fixture.Gate.Requests);
    }

    [Fact]
    public async Task BatchRejectsDuplicateIdsAndInvalidMessagesDoNotReserveIds()
    {
        await using var fixture = new McpFixture();
        await fixture.InitializeAsync();
        using var response = await fixture.SendAsync(new object[]
        {
            McpFixture.Call("write", "duplicate"), McpFixture.Call("write", "duplicate"),
            new { jsonrpc = "2.0", id = (object?)null, method = "tools/call", @params = new { name = "write" } },
            new { jsonrpc = "2.0", id = "valid", method = 42 }, McpFixture.Call("write", "valid")
        });
        var replies = await McpFixture.JsonAsync(response);
        Assert.Equal(5, replies.GetArrayLength());
        Assert.True(replies[0].TryGetProperty("result", out _));
        foreach (var index in new[] { 1, 2, 3 })
            Assert.Equal(-32600, replies[index].GetProperty("error").GetProperty("code").GetInt32());
        Assert.True(replies[4].TryGetProperty("result", out _));
        Assert.Equal(2, fixture.Tools.Calls.Count);
        Assert.Equal(2, fixture.Gate.Requests.Count);
        foreach (var id in new[] { "duplicate", "valid" })
        {
            using var ping = await fixture.SendAsync(new { jsonrpc = "2.0", id, method = "ping" });
            Assert.True((await McpFixture.JsonAsync(ping)).TryGetProperty("result", out _));
        }
    }
}
