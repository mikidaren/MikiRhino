namespace MikiRhino.McpServer.Localization;

public static class McpI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>
    {
        ["mcp.discoveryInvalid"] = ("MCP discovery requires a private regular file, a loopback endpoint and a valid running process.", "MCP 自动发现需要仅当前用户可访问的普通文件、回环端点及有效进程。"),
        ["mcp.discoveryWriteFailed"] = ("MCP discovery could not be published (stage: {0}, code: 0x{1:X8}).", "无法发布 MCP 自动发现文件（阶段：{0}，代码：0x{1:X8}）。"),
        ["mcp.options"] = ("MCP requires 127.0.0.1, a valid port and bounded request limits.", "MCP 需要 127.0.0.1、有效端口和受限的请求参数。"),
        ["mcp.document"] = ("MCP requires a nonzero, explicitly bound document identity.", "MCP 需要显式绑定的非零文档标识。"),
        ["mcp.state"] = ("The MCP server is not in a valid state for this operation.", "MCP 服务器当前状态不允许此操作。"),
        ["mcp.parse"] = ("Invalid JSON.", "JSON 无效。"),
        ["mcp.request"] = ("Invalid JSON-RPC request.", "JSON-RPC 请求无效。"),
        ["mcp.method"] = ("Unknown method.", "未知方法。"),
        ["mcp.params"] = ("Invalid method parameters or unknown tool.", "方法参数无效或工具未知。"),
        ["mcp.initialization"] = ("Complete MCP initialization before calling tools.", "请完成 MCP 初始化后再调用工具。"),
        ["mcp.approval"] = ("Approve external MCP operation", "批准外部 MCP 操作"),
        ["mcp.denied"] = ("The operation was declined. No tool was invoked.", "操作被拒绝，工具未执行。"),
        ["mcp.failed"] = ("The tool could not complete. Check the bound document and tool arguments.", "工具未能完成，请检查绑定文档和工具参数。"),
        ["mcp.started"] = ("MCP is listening at {0}. This server is bound to the current document. The displayed token is masked.", "MCP 正在 {0} 监听。服务器已绑定当前文档，显示的令牌已隐藏。"),
        ["mcp.stopped"] = ("MCP stopped. Pending operations were cancelled.", "MCP 已停止，待执行操作已取消。"),
        ["mcp.startFailed"] = ("MCP could not start. Check the active document and local port availability.", "MCP 无法启动，请检查活动文档和本地端口是否可用。"),
        ["mcp.copyPrompt"] = ("MCP client configuration", "MCP 客户端配置"),
        ["mcp.copyOption"] = ("CopyConfig", "复制配置"),
        ["mcp.copied"] = ("The full MCP configuration was copied to the clipboard. It grants access until MCP stops.", "完整 MCP 配置已复制到剪贴板，授权在 MCP 停止时失效。"),
        ["mcp.copyFailed"] = ("The MCP configuration could not be copied to the clipboard.", "MCP 配置无法复制到剪贴板。"),
        ["mcp.approve"] = ("Approve", "批准"),
        ["mcp.deny"] = ("Decline", "拒绝"),
        ["mcp.approvalDocument"] = ("External MCP request for document {0}. Review the tool name and exact arguments below.", "外部 MCP 请求，文档标识为 {0}。请审核下方工具名称和完整参数。")
    };

    public static string Text(string key, string locale = "en", params object[] arguments)
    {
        var message = Messages[key];
        return string.Format(System.Globalization.CultureInfo.InvariantCulture, locale == "zh-CN" ? message.Zh : message.En, arguments);
    }

    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale));
        error.Data["i18nKey"] = key;
        return error;
    }
}
