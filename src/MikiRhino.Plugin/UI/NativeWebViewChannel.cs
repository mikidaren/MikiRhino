using System.Reflection;
using Eto.Forms;
using MikiRhino.Host.Abstractions.Bridge;

namespace MikiRhino.Plugin.UI;

/// <summary>
/// Compatibility shim for Rhino 8.11's Eto, which predates WebView.MessageReceived.
/// Only the public, host-supplied WebView2 messaging surface is inspected. Application
/// messages still pass through UiBridgeCodec; no Rhino AI host or private API is used.
/// </summary>
internal sealed class NativeWebViewChannel : IDisposable
{
    private readonly List<(object Source, EventInfo Event, Delegate Handler)> _subscriptions = [];
    private readonly Action<string> _receive;
    private readonly Action _unavailable;
    private readonly Action _initialized;
    private readonly PanelNavigationPolicy _navigation;
    private readonly Func<System.Drawing.Color> _background;
    private object? _native;
    private object? _core;
    private ulong? _navigationId;
    private bool _disposed;
    private bool _failed;

    internal NativeWebViewChannel(WebView? view, PanelNavigationPolicy navigation, Action<string> receive,
        Action initialized, Action unavailable, Func<System.Drawing.Color> background)
    {
        _receive = receive;
        _unavailable = unavailable;
        _initialized = initialized;
        _navigation = navigation;
        _background = background;
        try
        {
            var native = NativeWebViewResolver.Find(view?.ControlObject) ?? throw PluginI18n.Error("panel.transportUnavailable");
            _native = native;
            UpdateBackground();
            Subscribe(native, "CoreWebView2InitializationCompleted", (_, args) =>
            {
                if (Read(args, "IsSuccess") is not true) { Fail(); return; }
                Attach(native);
            });
            if (Read(native, "CoreWebView2") is not null) Attach(native);
            // Eto owns initialization and its configured WebView2 environment. Do
            // not race it with EnsureCoreWebView2Async using different arguments.
        }
        catch (Exception) { Fail(); }
    }

    internal bool IsReady => _core is not null && !_failed && !_disposed;

    internal void BeginDocument(string html)
    {
        _navigationId = null;
        _navigation.BeginLoad(html);
    }

    internal void NavigateToHtml(string html)
    {
        if (!IsReady) throw PluginI18n.Error("panel.transportUnavailable");
        BeginDocument(html);
        Method(_core!, "NavigateToString", typeof(string)).Invoke(_core, [html]);
    }

    internal void UpdateBackground()
    {
        if (_native is not null && !_disposed) SetOptional(_native, "DefaultBackgroundColor", _background());
    }

    // A committed NavigateToString document may legitimately use about:blank.
    // Test its source against the existing navigation trust boundary, not a URL heuristic.
    internal bool HasDocument
    {
        get
        {
            if (!IsReady) return false;
            try
            {
                var source = Read(_core!, "Source") as string;
                return !string.IsNullOrEmpty(source) && _navigation.IsTrustedMessageSource(source, source);
            }
            catch (Exception) { return false; }
        }
    }

    internal void RefreshVisual()
    {
        if (_disposed || _native is null) return;
        try { UpdateBackground(); }
        catch (Exception) { /* A remounted WPF surface may not expose its background yet. */ }
        foreach (var name in new[] { "InvalidateVisual", "UpdateLayout" })
        {
            try { _native.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public, Type.EmptyTypes)?.Invoke(_native, null); }
            catch (Exception) { /* Optional visual recovery is best-effort, never a transport failure. */ }
        }
    }

    internal void Send(string json)
    {
        if (!IsReady) throw PluginI18n.Error("panel.transportUnavailable");
        try { Method(_core!, "PostWebMessageAsJson", typeof(string)).Invoke(_core, [json]); }
        catch (Exception) { Fail(); throw PluginI18n.Error("panel.transportUnavailable"); }
    }

    private void Attach(object native)
    {
        if (_core is not null || _disposed || _failed) return;
        try
        {
            var core = Read(native, "CoreWebView2");
            if (core?.GetType().FullName != "Microsoft.Web.WebView2.Core.CoreWebView2")
                throw PluginI18n.Error("panel.transportUnavailable");
            var settings = Read(core, "Settings") ?? throw PluginI18n.Error("panel.transportUnavailable");
            Set(settings, "IsWebMessageEnabled", true);
            Set(settings, "AreDevToolsEnabled", false);
            Set(settings, "AreDefaultContextMenusEnabled", false);
            Set(settings, "AreHostObjectsAllowed", false);
            SetOptional(settings, "IsPasswordAutosaveEnabled", false);
            SetOptional(settings, "IsGeneralAutofillEnabled", false);
            Subscribe(core, "WebMessageReceived", (_, args) =>
            {
                // NavigateToString may report data:text/html at navigation start but
                // about:blank as the committed document. Bind to the core's actual
                // top-level Source as well as the exact host-approved document.
                if (_failed || _disposed || !_navigation.IsTrustedMessageSource(Read(args, "Source") as string, Read(core, "Source") as string)) return;
                if (Read(args, "WebMessageAsJson") is string json && UiBridgeCodec.IsWithinMessageLimit(json)) _receive(json);
            });
            Subscribe(core, "NavigationStarting", (_, args) =>
            {
                if (Read(args, "Cancel") is true) return;
                var allowed = _navigation.AllowNativeNavigation(Read(args, "Uri") as string,
                    Read(args, "IsRedirected") is true, Read(args, "IsUserInitiated") is true);
                if (!allowed) Set(args, "Cancel", true);
                else _navigationId = Read(args, "NavigationId") as ulong?;
            });
            Subscribe(core, "NavigationCompleted", (_, args) =>
            {
                if (_navigationId is { } id && Read(args, "NavigationId") is ulong completed && id == completed && Read(args, "IsSuccess") is not true) Fail();
            });
            Subscribe(core, "FrameNavigationStarting", (_, args) => Set(args, "Cancel", true));
            Subscribe(core, "NewWindowRequested", (_, args) => Set(args, "Handled", true));
            Subscribe(core, "DownloadStarting", (_, args) => Set(args, "Cancel", true));
            Subscribe(core, "PermissionRequested", (_, args) =>
            {
                var property = args.GetType().GetProperty("State") ?? throw PluginI18n.Error("panel.transportUnavailable");
                property.SetValue(args, Enum.Parse(property.PropertyType, "Deny"));
            });
            _core = core;
            UpdateBackground();
            _initialized();
        }
        catch (Exception) { Fail(); }
    }

    private void Subscribe(object source, string name, Action<object?, object> callback)
    {
        var eventInfo = source.GetType().GetEvent(name, BindingFlags.Instance | BindingFlags.Public)
            ?? throw PluginI18n.Error("panel.transportUnavailable");
        // Retain the wrapper, delegate and subscription for the native control lifetime.
        var wrapper = new Callback((sender, args) =>
        {
            if (_disposed || _failed) return;
            try { callback(sender, args); } catch (Exception) { Fail(); }
        });
        var handler = Delegate.CreateDelegate(eventInfo.EventHandlerType!, wrapper,
            typeof(Callback).GetMethod(nameof(Callback.Invoke))!);
        eventInfo.AddEventHandler(source, handler);
        _subscriptions.Add((source, eventInfo, handler));
    }

    private static object? Read(object source, string name) =>
        source.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.GetValue(source);
    private static void Set(object source, string name, object value) =>
        (source.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)
            ?? throw PluginI18n.Error("panel.transportUnavailable")).SetValue(source, value);
    private static void SetOptional(object source, string name, object value) =>
        source.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public)?.SetValue(source, value);
    private static MethodInfo Method(object source, string name, params Type[] parameters) =>
        source.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public, parameters)
            ?? throw PluginI18n.Error("panel.transportUnavailable");

    private void Fail()
    {
        if (_failed || _disposed) return;
        _failed = true;
        _core = null;
        _unavailable();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var (source, eventInfo, handler) in _subscriptions) eventInfo.RemoveEventHandler(source, handler);
        _subscriptions.Clear();
        _core = null;
        _native = null;
    }

    private sealed class Callback(Action<object?, object> action)
    {
        public void Invoke(object? sender, object args) => action(sender, args);
    }
}
