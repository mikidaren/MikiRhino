using System.Globalization;
using System.Runtime.InteropServices;
using Eto.Drawing;
using Eto.Forms;
using MikiRhino.Agent.Safety;
using MikiRhino.Core.Configuration;
using MikiRhino.McpServer;
using MikiRhino.McpServer.Localization;
using MikiRhino.Plugin.Host;
using MikiRhino.Plugin.UI;
using MikiRhino.Skills.Catalog;
using MikiRhino.Skills.Loading;
using Rhino;
using Rhino.Commands;
using Rhino.Input;
using Rhino.Input.Custom;
using Command = Rhino.Commands.Command;

namespace MikiRhino.Plugin.Commands;

[Guid("e596dd81-ddcd-4b06-bdd5-09300bf98fea")]
public sealed class MikiRhinoMcpStart : Command
{
    public override string EnglishName => "MikiRhinoMcpStart";

    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        var locale = NativeMcpServer.Locale;
        try
        {
            var server = NativeMcpServer.Start(doc);
            RhinoApp.WriteLine(McpI18n.Text("mcp.started", locale, server.Endpoint!));
            RhinoApp.WriteLine(server.GetClientSnippet());
            using var choice = new GetOption();
            choice.SetCommandPrompt(McpI18n.Text("mcp.copyPrompt", locale));
            var copy = choice.AddOption("CopyConfig", McpI18n.Text("mcp.copyOption", locale));
            choice.AcceptNothing(true);
            if (choice.Get() == GetResult.Option && choice.OptionIndex() == copy)
            {
                try
                {
                    Clipboard.Instance.Text = server.GetClientSnippet(includeToken: true);
                    RhinoApp.WriteLine(McpI18n.Text("mcp.copied", locale));
                }
                catch (Exception) { RhinoApp.WriteLine(McpI18n.Text("mcp.copyFailed", locale)); return Result.Failure; }
            }
            return Result.Success;
        }
        catch (Exception) { RhinoApp.WriteLine(McpI18n.Text("mcp.startFailed", locale)); return Result.Failure; }
    }
}

[Guid("f4b1d3db-5500-4b81-8efb-cdcff18d12dd")]
public sealed class MikiRhinoMcpStop : Command
{
    public override string EnglishName => "MikiRhinoMcpStop";
    protected override Result RunCommand(RhinoDoc doc, RunMode mode)
    {
        NativeMcpServer.Stop();
        return Result.Success;
    }
}

// Independent of panel/provider execution mode. No secret enters the WebView or logs.
internal sealed class NativeMcpServer
{
    private static NativeMcpServer? _current;
    private readonly RhinoCadHost _host;
    private readonly RhinoPreviewConduit _preview;
    private readonly McpServerHost _server;
    private bool _stopping;
    internal static string Locale => CultureInfo.CurrentUICulture.Name == "zh-CN" ? "zh-CN" : "en";

    private NativeMcpServer(RhinoDoc document)
    {
        _host = new RhinoCadHost(document.RuntimeSerialNumber, Locale);
        _preview = new RhinoPreviewConduit(document.RuntimeSerialNumber, Locale);
        try
        {
            var builtIn = Path.Combine(Path.GetDirectoryName(typeof(NativeMcpServer).Assembly.Location)!, "skills", "builtin");
            var global = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "miki-rhino", "skills");
            var project = string.IsNullOrWhiteSpace(document.Path) ? null : Path.Combine(Path.GetDirectoryName(document.Path)!, ".miki-rhino", "skills");
            var settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MikiRhino", "settings.json");
            // The command is synchronous on Rhino's UI thread; load without capturing its context.
            var settings = Task.Run(() => new SettingsStore(settingsPath).LoadAsync()).GetAwaiter().GetResult();
            var catalog = new SkillCatalog(new SkillLoader().LoadInstallation(Path.GetDirectoryName(builtIn)!, global, project).Skills,
                settings.DisabledSkillIds);
            var tools = new SkillToolRegistry(new InProcessCadTools(_host, _preview, Locale), catalog, Locale);
            _server = new McpServerHost(tools, new SafetyGate(ExecutionMode.InteractiveApproval, ApproveAsync), document.RuntimeSerialNumber, locale: Locale);
            _host.MonitorPreview(Stop);
            _server.Start();
            RhinoDoc.ActiveDocumentChanged += ActiveDocumentChanged;
        }
        catch { _preview.Dispose(); _host.Dispose(); throw; }
    }

    internal static McpServerHost Start(RhinoDoc document)
    {
        if (_current is { } existing)
        {
            if (existing._stopping || existing._host.DocumentSerial != document.RuntimeSerialNumber) throw McpI18n.Error("mcp.state", Locale);
            return existing._server;
        }
        _current = new NativeMcpServer(document);
        return _current._server;
    }

    internal static void Stop()
    {
        if (_current is not { } current || current._stopping) return;
        current._stopping = true;
        RhinoDoc.ActiveDocumentChanged -= current.ActiveDocumentChanged;
        // Never block the Rhino UI while an invocation/approval is queued on that thread.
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
                finally { _current = null; RhinoApp.WriteLine(McpI18n.Text("mcp.stopped", Locale)); }
            }).ConfigureAwait(false);
        }
    }

    private void ActiveDocumentChanged(object? sender, DocumentEventArgs args)
    {
        if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber != _host.DocumentSerial) Stop();
    }

    private async Task<bool> ApproveAsync(ApprovalRequest request, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Form? form = null;
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        try
        {
            await UiThread.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                _host.BoundDocument();
                // External object/unit edits invalidate pending approval. Own synchronous
                // CAD commits retain the host's mutation scope and atomic Undo behavior.
                _host.MonitorPreview(Stop);
                var approve = new Button { Text = McpI18n.Text("mcp.approve", Locale) };
                var decline = new Button { Text = McpI18n.Text("mcp.deny", Locale) };
                approve.Click += (_, _) => completion.TrySetResult(true);
                decline.Click += (_, _) => completion.TrySetResult(false);
                form = new Form
                {
                    Title = request.Title, ClientSize = new Size(680, 420),
                    Content = new StackLayout
                    {
                        Padding = 12, Spacing = 10,
                        Items =
                        {
                            new Label { Text = McpI18n.Text("mcp.approvalDocument", Locale, _host.DocumentSerial) },
                            new TextArea { Text = request.Description, ReadOnly = true, Height = 310 },
                            new StackLayout { Orientation = Orientation.Horizontal, Spacing = 10, Items = { approve, decline } }
                        }
                    }
                };
                form.Closed += (_, _) => completion.TrySetResult(false);
                form.Show(); // Modeless: viewport navigation and native Stop remain available.
            }).ConfigureAwait(false);
            return await completion.Task.ConfigureAwait(false);
        }
        finally { await UiThread.Run(() => { form?.Close(); form?.Dispose(); }).ConfigureAwait(false); }
    }
}
