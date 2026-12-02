using MikiRhino.Plugin;

namespace MikiRhino.Host.Tests;

public sealed class ToolbarDisplayPolicyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingGroupReturnsVisibilityWithoutToolbarLookupOrScripts(bool visible)
    {
        var showGroupCalls = 0;

        var result = ToolbarDisplayPolicy.TryShow(
            showGroup: () => { showGroupCalls++; return visible; },
            hasToolbar: () => throw new InvalidOperationException("An existing group must not trigger toolbar lookup."),
            runScript: (_, _) => throw new InvalidOperationException("An existing group must not run scripts."));

        Assert.Equal(visible, result);
        Assert.Equal(1, showGroupCalls);
    }

    [Fact]
    public void MissingGroupShowsExistingToolbarWithSingleArgumentCommand()
    {
        var groupChecked = false;
        var toolbarChecked = false;
        var scripts = new List<(string Script, bool Echo)>();

        var result = ToolbarDisplayPolicy.TryShow(
            showGroup: () => { groupChecked = true; return null; },
            hasToolbar: () =>
            {
                Assert.True(groupChecked);
                toolbarChecked = true;
                return true;
            },
            runScript: (script, echo) =>
            {
                Assert.True(toolbarChecked);
                scripts.Add((script, echo));
                return true;
            });

        Assert.True(result);
        Assert.True(toolbarChecked);
        Assert.Collection(scripts, call =>
        {
            Assert.Equal("_-ShowToolbar \"MikiRhino\"", call.Script);
            Assert.False(call.Echo);
        });
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, false, false)]
    [InlineData(null, true, true)]
    [InlineData(null, true, false)]
    [InlineData(null, false, true)]
    [InlineData(null, false, false)]
    public void EveryPathAvoidsModalToolbarCommands(bool? groupVisible, bool toolbarExists, bool scriptSucceeds)
    {
        var scripts = new List<(string Script, bool Echo)>();

        var result = ToolbarDisplayPolicy.TryShow(
            showGroup: () => groupVisible,
            hasToolbar: () => toolbarExists,
            runScript: (script, echo) =>
            {
                scripts.Add((script, echo));
                Assert.DoesNotContain("_Toolbar", script, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("_-Toolbar", script, StringComparison.OrdinalIgnoreCase);
                return scriptSucceeds;
            });

        Assert.Equal(groupVisible ?? (toolbarExists && scriptSucceeds), result);
        Assert.Equal(groupVisible is null && toolbarExists ? 1 : 0, scripts.Count);
        Assert.All(scripts, call =>
        {
            Assert.Equal("_-ShowToolbar \"MikiRhino\"", call.Script);
            Assert.False(call.Echo);
        });
    }

    [Fact]
    public void MissingGroupAndToolbarReturnsFalseWithoutScripts()
    {
        var toolbarChecked = false;

        var result = ToolbarDisplayPolicy.TryShow(
            showGroup: () => null,
            hasToolbar: () => { toolbarChecked = true; return false; },
            runScript: (_, _) => throw new InvalidOperationException("A missing toolbar must not run scripts."));

        Assert.False(result);
        Assert.True(toolbarChecked);
    }
}
