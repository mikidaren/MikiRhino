using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using MikiRhino.Plugin.UI;

namespace MikiRhino.Host.Tests;

public sealed class PanelDocumentTests
{
    private const string Html = "<!doctype html><html><head></head><body><div id=\"app\">庭院</div><script>window.ready=true;</script></body></html>";

    [Theory]
    [InlineData("about:blank")]
    [InlineData("data:text/html,")]
    [InlineData("data:text/html;charset=utf-8,")]
    [InlineData("data:text/html;base64,")]
    public void OnlyHostIssuedHtmlCanStartOnceThroughBothNavigationLayers(string prefix)
    {
        var source = Source(prefix);
        var policy = new PanelNavigationPolicy();
        Assert.False(policy.AllowEtoNavigation(source));
        Assert.False(policy.AllowNativeNavigation(source));
        policy.BeginLoad(Html);
        Assert.True(policy.AllowEtoNavigation(source));
        Assert.True(policy.AllowNativeNavigation(source));
        Assert.True(policy.IsTrustedMessageSource(source));
        Assert.False(policy.AllowEtoNavigation(source));
        Assert.False(policy.AllowNativeNavigation(source));
        policy.MarkReady();
        Assert.False(policy.AllowEtoNavigation(source));
        Assert.False(policy.AllowNativeNavigation(source));
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://127.0.0.1:8787/v1")]
    [InlineData("file:///C:/secret.txt")]
    [InlineData("javascript:alert(1)")]
    [InlineData("about:blank#redirect")]
    [InlineData("data:text/html,<script>attack()</script>")]
    [InlineData("data:text/plain,hello")]
    [InlineData("data:text/html;base64,invalid!")]
    public void ExternalAndUncontrolledDataDocumentsAreRejectedEvenDuringBootstrap(string? source)
    {
        var policy = new PanelNavigationPolicy();
        policy.BeginLoad(Html);
        Assert.False(policy.AllowEtoNavigation(source));
        Assert.False(policy.AllowNativeNavigation(source));
        Assert.False(policy.IsTrustedMessageSource(source));
        Assert.True(policy.AllowNativeNavigation("about:blank"));
        Assert.False(policy.IsTrustedMessageSource(source));
    }

    [Fact]
    public void Net8OversizedBase64HtmlAllowsNullEtoPreflightButRequiresExactNativeBytes()
    {
        var html = "<html><body>" + new string('x', 250_000) + "庭院</body></html>";
        var source = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
        Assert.True(source.Length > 330_000);
        var policy = new PanelNavigationPolicy();
        Assert.False(policy.AllowEtoNavigation(null));
        policy.BeginLoad(html);
        Assert.True(policy.AllowEtoNavigation(null));
        Assert.False(policy.AllowEtoNavigation(null));
        Assert.False(policy.AllowEtoNavigation("https://example.com"));
        Assert.False(policy.AllowNativeNavigation(null));
        Assert.False(policy.IsTrustedMessageSource(null));
        Assert.False(policy.AllowNativeNavigation("https://example.com"));
        Assert.False(policy.AllowNativeNavigation(source, redirected: true));
        Assert.False(policy.AllowNativeNavigation(source, userInitiated: true));
        var wrong = "data:text/html;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(html + "!"));
        Assert.False(policy.AllowNativeNavigation(wrong));
        Assert.True(policy.AllowNativeNavigation(source));
        Assert.True(policy.IsTrustedMessageSource(source));
        Assert.False(policy.AllowNativeNavigation(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LongPercentEscapedUtf8AndBase64PayloadsRemainExact(bool base64)
    {
        const string fragment = "庭院%<🌿>";
        var html = string.Concat(Enumerable.Repeat(fragment, 40_000));
        var payload = base64
            ? Convert.ToBase64String(Encoding.UTF8.GetBytes(html)).Replace("=", "%3D", StringComparison.Ordinal)
            : string.Concat(Enumerable.Repeat(Uri.EscapeDataString(fragment), 40_000));
        // Force at least one percent escape even if the base64 length has no padding.
        if (base64) payload = "%" + ((int)payload[0]).ToString("X2") + payload[1..];
        var source = (base64 ? "data:text/html;charset=utf-8;base64," : "data:text/html;charset=utf-8,") + payload;
        Assert.True(source.Length > 65_519);
        var policy = new PanelNavigationPolicy();
        policy.BeginLoad(html);
        Assert.True(policy.AllowEtoNavigation(null));
        Assert.False(policy.AllowNativeNavigation(source + "%ZZ"));
        Assert.True(policy.AllowNativeNavigation(source));
    }

    [Fact]
    public void RedirectsAndUserInitiatedNavigationsNeverConsumeTheHostLoadPermission()
    {
        var policy = new PanelNavigationPolicy();
        policy.BeginLoad(Html);
        Assert.False(policy.AllowNativeNavigation("about:blank", redirected: true));
        Assert.False(policy.AllowNativeNavigation("about:blank", userInitiated: true));
        Assert.True(policy.AllowNativeNavigation("about:blank"));
        Assert.False(policy.AllowNativeNavigation("about:blank"));
    }

    [Fact]
    public void InitializationRetryIsOnceOnlyAndReadyHandshakeClosesBothGates()
    {
        var bootstrap = new PanelBootstrapState();
        Assert.True(bootstrap.TryInitializationRetry());
        Assert.False(bootstrap.TryInitializationRetry());
        var readyBootstrap = new PanelBootstrapState();
        readyBootstrap.MarkReady();
        Assert.False(readyBootstrap.TryInitializationRetry());
        var navigation = new PanelNavigationPolicy();
        navigation.BeginLoad(Html);
        navigation.MarkReady();
        Assert.False(navigation.AllowNativeNavigation("about:blank"));
        Assert.False(navigation.AllowEtoNavigation("about:blank"));
    }

    [Fact]
    public void ReopenRecoveryIsBoundedAndRequiresANewReadyHandshake()
    {
        var bootstrap = new PanelBootstrapState();
        Assert.False(bootstrap.TryReopenRecovery(false)); // Initial native initialization owns the first load.
        Assert.True(bootstrap.TryInitializationRetry());
        bootstrap.MarkReady();
        Assert.False(bootstrap.TryReopenRecovery(true));
        Assert.True(bootstrap.TryReopenRecovery(false));
        Assert.False(bootstrap.Ready);
        Assert.False(bootstrap.TryReopenRecovery(false));
        bootstrap.PanelHidden();
        Assert.True(bootstrap.TryReopenRecovery(false));
        bootstrap.MarkReady();
        bootstrap.PanelHidden();
        Assert.False(bootstrap.TryReopenRecovery(true));
    }

    [Fact]
    public void MessagesMustMatchTheAcceptedTopLevelDocument()
    {
        var policy = new PanelNavigationPolicy();
        policy.BeginLoad(Html);
        Assert.False(policy.IsTrustedMessageSource("about:blank"));
        Assert.False(policy.IsTrustedMessageSource("about:blank", "about:blank"));
        var source = Source("data:text/html;base64,");
        Assert.True(policy.AllowNativeNavigation(source));
        Assert.True(policy.IsTrustedMessageSource(source));
        Assert.False(policy.IsTrustedMessageSource("about:blank"));
        Assert.True(policy.IsTrustedMessageSource("about:blank", "about:blank"));
        Assert.False(policy.IsTrustedMessageSource("about:blank", "https://example.com"));
        Assert.False(policy.IsTrustedMessageSource("https://example.com", "https://example.com"));
        policy.BeginLoad(Html + "<!-- new -->");
        Assert.False(policy.IsTrustedMessageSource(source));
    }

    [Fact]
    public void EmbeddedHtmlContainsAppClassicInlineBundleAndRestrictiveInlineCapableCsp()
    {
        var assembly = Assembly.Load(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "PluginAssets", "MikiRhino.Plugin.rhp")));
        var html = EmbeddedPanelDocument.Read(assembly);
        Assert.Matches("id=[\"']app[\"']", html);
        Assert.DoesNotMatch("<script\\b[^>]*\\bcrossorigin\\b", html);
        Assert.DoesNotMatch("<script\\b[^>]*type=[\"']module[\"']", html);
        var app = Regex.Match(html, "id=[\"']app[\"']");
        Assert.Matches("<script(?:\\s[^>]*)?>[\\s\\S]+?</script>", html[app.Index..]);
        Assert.Contains("script-src 'unsafe-inline'", html);
        Assert.Contains("style-src 'unsafe-inline'", html);
        Assert.Contains("connect-src 'none'", html);
        Assert.Contains("frame-src 'none'", html);
        Assert.Contains("object-src 'none'", html);
        Assert.Contains("form-action 'none'", html);
        Assert.True(html.IndexOf("Content-Security-Policy", StringComparison.Ordinal) < html.IndexOf("<script", StringComparison.Ordinal));
    }

    private static string Source(string prefix) => prefix == "about:blank" ? prefix :
        prefix.EndsWith(";base64,", StringComparison.Ordinal) ? prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(Html)) : prefix + Uri.EscapeDataString(Html);
}
