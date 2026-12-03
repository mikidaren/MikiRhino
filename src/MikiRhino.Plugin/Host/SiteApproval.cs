using Eto.Drawing;
using Eto.Forms;
using MikiRhino.Agent.Safety;
using MikiRhino.Plugin.UI;
using Rhino;

namespace MikiRhino.Plugin.Host;

/// <summary>Native consent also protects direct/MCP invocations that do not originate in the panel.</summary>
internal static class SiteApproval
{
    internal static async Task<bool> RequestAsync(RhinoCadHost host, ApprovalRequest request,
        string locale, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Form? form = null;
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        void Changed(object? sender, DocumentEventArgs args)
        {
            if (RhinoDoc.ActiveDoc?.RuntimeSerialNumber != host.DocumentSerial) completion.TrySetResult(false);
        }
        void Closed(object? sender, DocumentEventArgs args)
        {
            if (args.DocumentSerialNumber == host.DocumentSerial) completion.TrySetResult(false);
        }
        try
        {
            await UiThread.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                host.BoundDocument();
                var approve = new Button { Text = SiteHostMessages.Text("approve", locale) };
                var decline = new Button { Text = SiteHostMessages.Text("decline", locale) };
                approve.Click += (_, _) => completion.TrySetResult(true);
                decline.Click += (_, _) => completion.TrySetResult(false);
                form = new Form
                {
                    Title = request.Title, ClientSize = new Size(620, 350),
                    Owner = Rhino.UI.RhinoEtoApp.MainWindowForDocument(host.BoundDocument()), Topmost = true,
                    Content = new StackLayout
                    {
                        Padding = 16, Spacing = 12,
                        Items = { new TextArea { Text = request.Description, ReadOnly = true, Height = 260 },
                            new StackLayout { Orientation = Orientation.Horizontal, Spacing = 12, Items = { approve, decline } } }
                    }
                };
                form.Closed += (_, _) => completion.TrySetResult(false);
                RhinoDoc.ActiveDocumentChanged += Changed;
                RhinoDoc.CloseDocument += Closed;
                form.Show();
            }).ConfigureAwait(false);
            return await completion.Task.ConfigureAwait(false);
        }
        finally
        {
            await UiThread.Run(() =>
            {
                RhinoDoc.ActiveDocumentChanged -= Changed;
                RhinoDoc.CloseDocument -= Closed;
                form?.Close(); form?.Dispose();
            }).ConfigureAwait(false);
        }
    }
}

internal static class SiteHostMessages
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["approve"] = ("Approve import", "批准导入"), ["decline"] = ("Decline", "拒绝"),
            ["title"] = ("Import OSM site context", "导入 OSM 场地环境"),
            ["network"] = ("Send the location and radius below to the listed HTTPS Overpass endpoint(s), then add site geometry to the bound Rhino document in one undoable batch.", "将以下位置和半径发送到所列 HTTPS Overpass 端点，随后向绑定的 Rhino 文档添加场地几何，可一次撤销。"),
            ["local"] = ("Read this local OSM/GeoJSON file and add site geometry to the bound Rhino document in one undoable batch. No network request will be made.", "读取此本地 OSM/GeoJSON 文件，向绑定的 Rhino 文档添加场地几何，可一次撤销。此操作不联网。"),
            ["denied"] = ("Site import was not approved; no input was read or geometry written.", "场地导入未获批准，未读取数据或写入几何。"),
            ["drift"] = ("The document changed while site import was pending. Request a new import.", "等待场地导入时文档已改变，请重新请求导入。"),
            ["geometry"] = ("Site geometry is invalid or cannot be represented as an upright extrusion.", "场地几何无效或无法表示为竖直拉伸体。"),
            ["missing"] = ("No site boundary is available. Supply a convex sitePolygonM or import site context first.", "没有可用场地边界，请提供凸多边形 sitePolygonM 或先导入场地环境。"),
            ["layer"] = ("A site layer is locked, referenced, or unavailable.", "场地图层被锁定、属于参照或不可用。"),
            ["failed"] = ("Site import failed. Check the input, endpoint, and document state.", "场地导入失败，请检查输入、端点和文档状态。"),
            ["summary"] = ("Buildings: {0} · FAR: {1:F2} · Coverage: {2:P1} · P90: {3:F1} m", "建筑：{0} · 容积率：{1:F2} · 覆盖率：{2:P1} · P90：{3:F1} 米")
        };

    internal static string Text(string key, string locale, params object[] values)
    {
        var pair = Messages.TryGetValue(key, out var item) ? item : Messages["failed"];
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, locale == "zh-CN" ? pair.Zh : pair.En, values);
    }
    internal static InvalidOperationException Error(string key, string locale)
    {
        var error = new InvalidOperationException(Text(key, locale));
        error.Data["i18nKey"] = "site.host." + key;
        return error;
    }
}
