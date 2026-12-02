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
    public void MissingGroupShowsExistingToolbarWithPreferredCommand()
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
            Assert.Equal("_-ShowToolbar \"MikiRhino.Plugin\" \"MikiRhino\" _Enter", call.Script);
            Assert.False(call.Echo);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PreferredCommandFailureReturnsFallbackResult(bool fallbackSucceeds)
    {
        var scripts = new List<(string Script, bool Echo)>();

        var result = ToolbarDisplayPolicy.TryShow(
            showGroup: () => null,
            hasToolbar: () => true,
            runScript: (script, echo) =>
            {
                scripts.Add((script, echo));
                return scripts.Count == 2 && fallbackSucceeds;
            });

        Assert.Equal(fallbackSucceeds, result);
        Assert.Collection(scripts,
            call =>
            {
                Assert.Equal("_-ShowToolbar \"MikiRhino.Plugin\" \"MikiRhino\" _Enter", call.Script);
                Assert.False(call.Echo);
            },
            call =>
            {
                Assert.Equal("_-Toolbar _Collection \"MikiRhino.Plugin\" _Toolbar \"MikiRhino\" _Show _Enter", call.Script);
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
