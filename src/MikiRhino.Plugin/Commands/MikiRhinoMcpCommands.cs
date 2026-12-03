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

// Native approvals remain modeless and bound to the Rhino document. No secret enters the WebView or logs.
internal sealed partial class NativeMcpServer
{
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
                _host.MonitorMcpPreview(() =>
                {
                    completion.TrySetResult(false);
                    _preview.Clear();
                });
                var approve = new Button { Text = McpI18n.Text("mcp.approve", Locale) };
                var decline = new Button { Text = McpI18n.Text("mcp.deny", Locale) };
                approve.Click += (_, _) => completion.TrySetResult(true);
                decline.Click += (_, _) => completion.TrySetResult(false);
                form = new Form
                {
                    Title = request.Title, ClientSize = new Size(680, 420),
                    Owner = Rhino.UI.RhinoEtoApp.MainWindowForDocument(_host.BoundDocument()), Topmost = true,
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
