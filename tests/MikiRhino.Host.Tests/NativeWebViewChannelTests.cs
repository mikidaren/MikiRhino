using System.Drawing;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.Plugin.UI;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MikiRhino.Host.Tests;

public sealed class NativeWebViewChannelTests
{
    private const string Html = "<!doctype html><html><head></head><body>host document</body></html>";

    [Fact]
    public void PanelDoesNotSubscribeToEtoNavigationEvents()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "MikiRhino.sln")))
            root = Directory.GetParent(root)?.FullName
                ?? throw new InvalidOperationException("MikiRhino repository root not found.");
        var source = File.ReadAllText(Path.Combine(root, "src", "MikiRhino.Plugin", "UI", "MikiRhinoPanel.cs"));
        Assert.DoesNotMatch(@"\.\s*(?:DocumentLoading|OpenNewWindow)\s*\+=", source);
    }

    [Fact]
    public void NativeOversizedHtmlNavigationAcceptsReadyAndBlocksExternalNavigationAndWindows()
    {
        var core = new CoreWebView2();
        var native = new WebView2 { CoreWebView2 = core };
        var received = new List<string>();
        using var channel = Channel(native, receive: received.Add);
        var html = "<html><body>" + new string('x', 220_000) + "庭院</body></html>";
        const string ready = """{"kind":"request","id":"ready-1","type":"ready","payload":{}}""";

        core.Message("about:blank", ready);
        Assert.Empty(received);
        channel.NavigateToHtml(html);

        Assert.Equal(html, core.LastNavigatedHtml);
        var navigation = core.LastStringNavigation;
        Assert.NotNull(navigation);
        var source = navigation.Uri!;
        Assert.True(source.Length > 70_000);
        Assert.False(navigation.Cancel);
        core.Source = "about:blank"; // NavigateToString's committed document URL.
        core.Message("https://example.com", ready);
        core.Message("about:blank", ready);
        var (_, request) = UiBridgeCodec.ParseRequest(Assert.Single(received));
        Assert.IsType<ReadyRequest>(request);
        Assert.True(core.Navigate("https://example.com").Cancel);
        Assert.True(core.Navigate(source).Cancel);
        Assert.True(core.Window("https://example.com").Handled);
        Assert.True(core.Window(source).Handled);
        Assert.True(channel.IsReady);
    }

    [Fact]
    public void InitializationInstallsGuardsBeforeNotifyingAndAppliesBackground()
    {
        var native = new WebView2();
        var initialized = 0;
        var failed = 0;
        using var channel = Channel(native, initialized: () => initialized++, unavailable: () => failed++);
        Assert.False(channel.IsReady);
        native.FinishInitialization(true);
        Assert.True(channel.IsReady);
        Assert.Equal(1, initialized);
        Assert.Equal(0, failed);
        Assert.Equal(Color.FromArgb(13, 17, 20), native.DefaultBackgroundColor);
        Assert.True(native.CoreWebView2!.Settings.IsWebMessageEnabled);
        Assert.False(native.CoreWebView2.Settings.AreDevToolsEnabled);
        Assert.False(native.CoreWebView2.Settings.AreHostObjectsAllowed);
        Assert.False(native.CoreWebView2.Settings.IsPasswordAutosaveEnabled);
    }

    [Fact]
    public void VisualRefreshDoesNotFailTransportWhenAnOptionalLayoutMethodThrows()
    {
        var core = new CoreWebView2();
        var native = new WebView2 { CoreWebView2 = core, ThrowOnInvalidate = true };
        var failures = 0;
        using var channel = Channel(native, unavailable: () => failures++);
        Assert.False(channel.HasDocument);
        channel.NavigateToHtml(Html);
        Assert.True(channel.HasDocument);
        native.DefaultBackgroundColor = Color.White;
        channel.RefreshVisual();
        Assert.Equal(1, native.InvalidateCalls);
        Assert.Equal(1, native.LayoutCalls);
        Assert.Equal(Color.FromArgb(13, 17, 20), native.DefaultBackgroundColor);
        Assert.Equal(0, failures);
        Assert.True(channel.IsReady);
        core.Source = "";
        Assert.False(channel.HasDocument);
        core.Source = "https://example.com";
        Assert.False(channel.HasDocument);
    }

    [Fact]
    public void NavigateToHtmlPrimesDocumentBeforeCallingNativeNavigateToString()
    {
        var core = new CoreWebView2();
        var native = new WebView2 { CoreWebView2 = core };
        var received = new List<string>();
        using var channel = Channel(native, receive: received.Add);

        channel.NavigateToHtml(Html);

        Assert.Equal(Html, core.LastNavigatedHtml);
        Assert.NotNull(core.LastStringNavigation);
        Assert.False(core.LastStringNavigation!.Cancel);
        core.Message("about:blank", "{}");
        Assert.Single(received);
        Assert.True(core.Navigate("about:blank").Cancel);
    }

    [Fact]
    public void NavigateToHtmlRejectsUninitializedChannel()
    {
        var native = new WebView2();
        using var channel = Channel(native);

        Assert.Throws<InvalidOperationException>(() => channel.NavigateToHtml(Html));
        native.FinishInitialization(true);

        Assert.Null(native.CoreWebView2!.LastNavigatedHtml);
        Assert.True(native.CoreWebView2.Navigate("about:blank").Cancel);
    }

    [Fact]
    public void NavigateToHtmlRejectsDisposedChannel()
    {
        var core = new CoreWebView2();
        var native = new WebView2 { CoreWebView2 = core };
        using var channel = Channel(native);
        channel.Dispose();

        Assert.Throws<InvalidOperationException>(() => channel.NavigateToHtml(Html));
        Assert.Null(core.LastNavigatedHtml);
    }

    [Fact]
    public void InitialDataNavigationWorksAndOnlyCurrentTopLevelMessagesArrive()
    {
        var native = new WebView2 { CoreWebView2 = new CoreWebView2() };
        var received = new List<string>();
        using var channel = Channel(native, receive: received.Add);
        channel.BeginDocument(Html);
        var core = native.CoreWebView2;
        var source = "data:text/html;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Html));
        Assert.False(core.Navigate(source).Cancel);
        core.Source = "about:blank"; // NavigateToString's committed document URL.
        core.Message("about:blank", "{\"type\":\"ready\"}");
        core.Message("https://example.com", "untrusted");
        core.Message("about:blank", new string('x', 12 * 1024 * 1024 + 1));
        Assert.Single(received);
        Assert.True(core.Navigate("about:blank").Cancel);
        Assert.True(core.Navigate(source).Cancel);
        channel.Send("{\"type\":\"hydrate\"}");
        Assert.Equal("{\"type\":\"hydrate\"}", core.LastPostedJson);
    }

    [Theory]
    [InlineData("https://example.com")]
    [InlineData("http://127.0.0.1")]
    [InlineData("file:///C:/secret.txt")]
    [InlineData("javascript:alert(1)")]
    public void ExternalNavigationFramesWindowsDownloadsAndPermissionsStayBlocked(string uri)
    {
        var native = new WebView2 { CoreWebView2 = new CoreWebView2() };
        using var channel = Channel(native);
        channel.BeginDocument(Html);
        var core = native.CoreWebView2;
        Assert.True(core.Navigate(uri).Cancel);
        Assert.True(core.Frame("about:blank").Cancel);
        Assert.True(core.Window(uri).Handled);
        Assert.True(core.Download().Cancel);
        Assert.Equal(PermissionState.Deny, core.Permission().State);
        Assert.False(core.Navigate("about:blank").Cancel);
    }

    [Fact]
    public void RuntimeFailureAndAcceptedDocumentFailureAreReportedOnce()
    {
        var failed = 0;
        var native = new WebView2();
        using (var channel = Channel(native, unavailable: () => failed++))
        {
            native.FinishInitialization(false);
            native.FinishInitialization(false);
            Assert.False(channel.IsReady);
            Assert.Equal(1, failed);
        }
        native = new WebView2 { CoreWebView2 = new CoreWebView2() };
        using var loaded = Channel(native, unavailable: () => failed++);
        loaded.BeginDocument(Html);
        Assert.False(native.CoreWebView2.Navigate("about:blank").Cancel);
        native.CoreWebView2.Complete(false, 1);
        Assert.False(loaded.IsReady);
        Assert.Equal(2, failed);
    }

    [Fact]
    public void DisposalUnhooksNativeCallbacksAndRejectsFurtherMessages()
    {
        var native = new WebView2 { CoreWebView2 = new CoreWebView2() };
        var received = 0;
        var channel = Channel(native, receive: _ => received++);
        channel.BeginDocument(Html);
        native.CoreWebView2.Navigate("about:blank");
        channel.Dispose();
        native.CoreWebView2.Message("about:blank", "{}");
        Assert.Equal(0, received);
        Assert.False(channel.IsReady);
        Assert.Throws<InvalidOperationException>(() => channel.Send("{}"));
        Assert.False(native.CoreWebView2.Window("https://example.com").Handled);
    }

    private static NativeWebViewChannel Channel(WebView2 native, Action<string>? receive = null,
        Action? initialized = null, Action? unavailable = null) =>
        new(new Eto.Forms.WebView { ControlObject = native }, new PanelNavigationPolicy(), receive ?? (_ => { }),
            initialized ?? (() => { }), unavailable ?? (() => { }), () => Color.FromArgb(13, 17, 20));
}
