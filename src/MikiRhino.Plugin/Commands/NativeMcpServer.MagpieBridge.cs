using System.Globalization;
using MikiRhino.Agent.Safety;
using MikiRhino.Core.Configuration;
using MikiRhino.Host.Abstractions.Bridge;
using MikiRhino.McpServer;
using MikiRhino.McpServer.Localization;
using MikiRhino.Plugin.Host;
using MikiRhino.Plugin.UI;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using Rhino;

namespace MikiRhino.Plugin.Commands;

// Lifecycle transitions run on Rhino's UI thread. A retiring host is fully cancelled before rebinding.
internal sealed partial class NativeMcpServer
{
    private static NativeMcpServer? _current;
    private static bool _initialized, _enabled, _shutdown, _subscribed, _autoStart;
    private static long _generation;
    private readonly RhinoCadHost _host;
    private readonly RhinoPreviewConduit _preview;
    private readonly McpServerHost _server;
    private readonly SafetyGate _safety;
    private string _documentName;
    private bool _stopping;
    internal static event EventHandler? StatusChanged;
    internal static string Locale => CultureInfo.CurrentUICulture.Name == "zh-CN" ? "zh-CN" : "en";
    private static readonly string[] Capabilities = ["cad", "site", "grasshopper", "openbim", "analysis", "drawing", "options"];

    internal static McpBridgeStatus Status => _current is { _stopping: false } current
        ? new(true, _autoStart, current._server.Endpoint!.AbsoluteUri, current._documentName, Environment.ProcessId)
        : new(false, _autoStart);

    internal static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;
        AppDomain.CurrentDomain.DomainUnload += Unloading;
        AppDomain.CurrentDomain.ProcessExit += Unloading;
        _ = LoadAutoStartAsync(_generation);
    }

    private static async Task LoadAutoStartAsync(long generation)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MikiRhino", "settings.json");
            var settings = await new SettingsStore(path).LoadAsync().ConfigureAwait(false);
            await UiThread.Run(() => { if (!_shutdown && _generation == generation) SetAutoStart(settings.AutoStartMcpBridge); }).ConfigureAwait(false);
        }
        catch (Exception) { await UiThread.Run(() => RhinoApp.WriteLine(McpI18n.Text("mcp.startFailed", Locale))).ConfigureAwait(false); }
    }

    internal static void SetAutoStart(bool autoStart)
    {
        _autoStart = autoStart;
        if (!autoStart) Stop();
        else
        {
            _generation++;
            _enabled = !_shutdown;
            Subscribe(_enabled);
            TryStartActive();
        }
        Changed();
    }

    internal static void SetExecutionMode(bool yolo)
    {
        if (_current is { _stopping: false } current)
            current._safety.Mode = yolo ? ExecutionMode.YoloAutoApprove : ExecutionMode.InteractiveApproval;
    }

    private NativeMcpServer(RhinoDoc document)
    {
        _documentName = document.Name ?? "";
        _host = new RhinoCadHost(document.RuntimeSerialNumber, Locale);
        _preview = new RhinoPreviewConduit(document.RuntimeSerialNumber, Locale);
        McpServerHost? server = null;
        try
        {
            _host.MonitorMcpPreview(_preview.Clear);
            var builtIn = Path.Combine(Path.GetDirectoryName(typeof(NativeMcpServer).Assembly.Location)!, "skills", "builtin");
            var global = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "miki-rhino", "skills");
            var project = string.IsNullOrWhiteSpace(document.Path) ? null : Path.Combine(Path.GetDirectoryName(document.Path)!, ".miki-rhino", "skills");
            var settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MikiRhino", "settings.json");
            // Starts synchronously on Rhino's UI thread; load without capturing its context.
            var settings = Task.Run(() => new SettingsStore(settingsPath).LoadAsync()).GetAwaiter().GetResult();
            var catalog = new SkillCatalog(new SkillLoader().LoadInstallation(Path.GetDirectoryName(builtIn)!, global, project).Skills,
                settings.DisabledSkillIds);
            var tools = new SkillToolRegistry(new InProcessCadTools(_host, _preview, Locale), catalog, Locale);
            _safety = new SafetyGate(settings.Yolo ? ExecutionMode.YoloAutoApprove : ExecutionMode.InteractiveApproval, ApproveAsync);
            _server = server = new McpServerHost(tools, _safety, document.RuntimeSerialNumber,
                new McpServerOptions { RequireApprovalForWrites = false }, locale: Locale);
            _server.Start();
            Publish(document);
        }
        catch
        {
            if (server is not null) _ = server.DisposeAsync();
            _preview.Dispose(); _host.Dispose(); throw;
        }
    }

    private void Publish(RhinoDoc document)
    {
        _documentName = document.Name ?? "";
        _server.PublishDiscovery(typeof(NativeMcpServer).Assembly.GetName().Version?.ToString() ?? "0.2.0",
            RhinoApp.Version.ToString(), _documentName, Capabilities);
    }

    internal static McpServerHost Start(RhinoDoc document)
    {
        if (_shutdown) throw McpI18n.Error("mcp.state", Locale);
        _generation++;
        _enabled = true;
        Subscribe(true);
        if (_current is { } existing)
        {
            if (existing._stopping || existing._host.DocumentSerial != document.RuntimeSerialNumber) throw McpI18n.Error("mcp.state", Locale);
            existing.Publish(document);
        }
        else _current = new NativeMcpServer(document);
        Changed();
        return _current._server;
    }

    internal static void Stop()
    {
        _generation++;
        _enabled = false;
        Subscribe(false);
        StopCurrent();
        if (_current is null) McpBridgeDiscovery.Clear(Environment.ProcessId);
        Changed();
    }

    internal static void StartWhenReady(RhinoDoc document)
    {
        if (_shutdown) throw McpI18n.Error("mcp.state", Locale);
        if (_current is not { _stopping: true }) { Start(document); return; }
        // A rapid Stop → Start from Settings requests the next binding without reviving the retiring host.
        _generation++;
        _enabled = true;
        Subscribe(true);
        Changed();
    }

    private static void StopCurrent()
    {
        if (_current is not { _stopping: false } current) return;
        current._stopping = true;
        // DisposeAsync synchronously stops accepting requests and removes discovery before its first await.
        _ = current.StopAsync();
    }

    private async Task StopAsync()
    {
        try { await _server.DisposeAsync().ConfigureAwait(false); }
        finally
        {
            await UiThread.Run(() =>
            {
                try { _preview.Dispose(); _host.Dispose(); }
                finally
                {
                    if (ReferenceEquals(_current, this)) _current = null;
                    if (!_shutdown) { RhinoApp.WriteLine(McpI18n.Text("mcp.stopped", Locale)); TryStartActive(); Changed(); }
                }
            }).ConfigureAwait(false);
        }
    }

    private static void TryStartActive()
    {
        if (!_enabled || _shutdown || _current is not null || RhinoDoc.ActiveDoc is not { } document) return;
        try { _current = new NativeMcpServer(document); }
        catch (Exception) { RhinoApp.WriteLine(McpI18n.Text("mcp.startFailed", Locale)); }
        Changed();
    }

    private static void ActiveDocumentChanged(object? sender, DocumentEventArgs args)
    {
        if (!_enabled) return;
        if (_current is { } current && RhinoDoc.ActiveDoc?.RuntimeSerialNumber != current._host.DocumentSerial) StopCurrent();
        else RefreshActive();
        TryStartActive();
        Changed();
    }

    private static void DocumentSaved(object? sender, DocumentSaveEventArgs args) => RefreshActive();
    private static void RefreshActive()
    {
        if (_current is not { _stopping: false } current || RhinoDoc.ActiveDoc is not { } document || document.RuntimeSerialNumber != current._host.DocumentSerial) return;
        try { current.Publish(document); Changed(); }
        catch (Exception) { Stop(); RhinoApp.WriteLine(McpI18n.Text("mcp.startFailed", Locale)); }
    }

    private static void Subscribe(bool enabled)
    {
        if (_subscribed == enabled) return;
        _subscribed = enabled;
        if (enabled) { RhinoDoc.ActiveDocumentChanged += ActiveDocumentChanged; RhinoDoc.EndSaveDocument += DocumentSaved; }
        else { RhinoDoc.ActiveDocumentChanged -= ActiveDocumentChanged; RhinoDoc.EndSaveDocument -= DocumentSaved; }
    }

    private static void Changed()
    {
        if (_shutdown || StatusChanged is not { } handlers) return;
        foreach (EventHandler handler in handlers.GetInvocationList())
            try { handler(null, EventArgs.Empty); }
            catch (Exception) { /* A failed/closed panel must not interrupt the native bridge lifecycle. */ }
    }
    private static void Unloading(object? sender, EventArgs args) => Shutdown();
    internal static void Shutdown()
    {
        _shutdown = true;
        try { Stop(); }
        catch (Exception) { /* Shutdown must continue even after the native UI has gone away. */ }
        finally
        {
            McpBridgeDiscovery.Clear(Environment.ProcessId);
            AppDomain.CurrentDomain.DomainUnload -= Unloading;
            AppDomain.CurrentDomain.ProcessExit -= Unloading;
        }
    }
}
