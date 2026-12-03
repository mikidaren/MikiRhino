// Public-surface stand-ins exercise the production reflection/event adapter on
// Linux. Real WPF WebView2 initialization and Rhino docking remain Windows checks.
namespace Eto.Forms
{
    public sealed class WebView { public object? ControlObject { get; init; } }
}

namespace Microsoft.Web.WebView2.Wpf
{
    public class WebView2
    {
        public Core.CoreWebView2? CoreWebView2 { get; set; }
        public System.Drawing.Color DefaultBackgroundColor { get; set; }
        public bool ThrowOnInvalidate { get; set; }
        public int InvalidateCalls { get; private set; }
        public int LayoutCalls { get; private set; }
        public void InvalidateVisual()
        {
            InvalidateCalls++;
            if (ThrowOnInvalidate) throw new InvalidOperationException("Detached layout");
        }
        public void UpdateLayout() => LayoutCalls++;
        public event EventHandler<Core.WebViewArgs>? CoreWebView2InitializationCompleted;
        public void FinishInitialization(bool success)
        {
            if (success) CoreWebView2 = new();
            CoreWebView2InitializationCompleted?.Invoke(this, new() { IsSuccess = success });
        }
    }
}

namespace Microsoft.Web.WebView2.Core
{
    public enum PermissionState { Default, Deny }
    public sealed class WebViewArgs : EventArgs
    {
        public string? Uri { get; init; }
        public string? Source { get; init; }
        public string? WebMessageAsJson { get; init; }
        public bool Cancel { get; set; }
        public bool Handled { get; set; }
        public bool IsSuccess { get; init; }
        public bool IsRedirected { get; init; }
        public bool IsUserInitiated { get; init; }
        public ulong NavigationId { get; init; } = 1;
        public PermissionState State { get; set; }
    }
    public sealed class WebViewSettings
    {
        public bool IsWebMessageEnabled { get; set; }
        public bool AreDevToolsEnabled { get; set; } = true;
        public bool AreDefaultContextMenusEnabled { get; set; } = true;
        public bool AreHostObjectsAllowed { get; set; } = true;
        public bool IsPasswordAutosaveEnabled { get; set; } = true;
        public bool IsGeneralAutofillEnabled { get; set; } = true;
    }
    public sealed class CoreWebView2
    {
        public string Source { get; set; } = "about:blank";
        public WebViewSettings Settings { get; } = new();
        public string? LastPostedJson { get; private set; }
        public string? LastNavigatedHtml { get; private set; }
        public WebViewArgs? LastStringNavigation { get; private set; }
        public event EventHandler<WebViewArgs>? WebMessageReceived;
        public event EventHandler<WebViewArgs>? NavigationStarting;
        public event EventHandler<WebViewArgs>? NavigationCompleted;
        public event EventHandler<WebViewArgs>? FrameNavigationStarting;
        public event EventHandler<WebViewArgs>? NewWindowRequested;
        public event EventHandler<WebViewArgs>? DownloadStarting;
        public event EventHandler<WebViewArgs>? PermissionRequested;
        public void PostWebMessageAsJson(string json) => LastPostedJson = json;
        public void NavigateToString(string htmlContent)
        {
            LastNavigatedHtml = htmlContent;
            var uri = "data:text/html;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(htmlContent));
            LastStringNavigation = Navigate(uri);
        }
        public void Message(string source, string json) => WebMessageReceived?.Invoke(this, new() { Source = source, WebMessageAsJson = json });
        public void Complete(bool success, ulong id) => NavigationCompleted?.Invoke(this, new() { IsSuccess = success, NavigationId = id });
        public WebViewArgs Navigate(string uri) => Raise(NavigationStarting, new() { Uri = uri });
        public WebViewArgs Frame(string uri) => Raise(FrameNavigationStarting, new() { Uri = uri });
        public WebViewArgs Window(string uri) => Raise(NewWindowRequested, new() { Uri = uri });
        public WebViewArgs Download() => Raise(DownloadStarting, new());
        public WebViewArgs Permission() => Raise(PermissionRequested, new());
        private WebViewArgs Raise(EventHandler<WebViewArgs>? handler, WebViewArgs args) { handler?.Invoke(this, args); return args; }
    }
}
