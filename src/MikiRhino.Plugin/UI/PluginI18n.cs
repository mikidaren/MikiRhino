namespace MikiRhino.Plugin.UI;

internal static class PluginI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["panel.title"] = ("MikiRhino", "MikiRhino"),
            ["panel.runTitle"] = ("MikiRhino — modeling turn", "MikiRhino — 建模回合"),
            ["panel.missingBundle"] = ("Build the panel with npm ci && npm run build in ui/, then rebuild the plugin.", "请在 ui/ 中运行 npm ci && npm run build，然后重新构建插件。"),
            ["panel.transportUnavailable"] = ("The native WebView2 message channel is unavailable. Update or repair the Rhino WebView2 installation, then reopen this panel.", "原生 WebView2 消息通道不可用。请更新或修复 Rhino 的 WebView2 安装，然后重新打开面板。"),
            ["panel.requestFailed"] = ("The request could not be completed. Check the selected document and provider settings.", "请求未能完成。请检查当前文档和提供方设置。"),
            ["panel.noDocument"] = ("Open a Rhino document before starting a modeling turn.", "请先打开 Rhino 文档，再开始建模回合。"),
            ["panel.busy"] = ("Stop the current turn before changing settings or starting another conversation.", "请先停止当前回合，再更改设置或开始另一段对话。"),
            ["panel.newChatRequired"] = ("Start a new chat before continuing after a document change or a rolled-back turn.", "文档切换或回合回滚后，请先新建对话再继续。"),
            ["panel.rolledBack"] = ("The modeling turn did not complete. Its document edits were rolled back. Start a new chat before continuing.", "建模回合未完成，文档修改已回滚。请先新建对话再继续。"),
            ["panel.cleanupFailed"] = ("The document transaction could not be finalized safely. Inspect the document and its undo history before starting a new chat.", "文档事务未能安全结束。请检查文档及其撤销历史，然后新建对话。"),
            ["panel.previewCurrent"] = ("The preview shows the currently known object diff. Pending Python code is executed only after Apply; this preview does not execute it.", "预览显示当前已知对象差异。待审批的 Python 代码仅在应用后执行；此预览不会运行代码。"),
            ["panel.settingsSaved"] = ("Provider settings saved. Credentials are bound to this provider and endpoint.", "提供方设置已保存。凭据绑定于此提供方和端点。"),
            ["panel.toolDone"] = ("Tool completed; inspect the result before accepting the turn.", "工具已完成；请检查结果后再接受此回合。"),
            ["panel.toolError"] = ("The tool reported a failure.", "工具报告失败。"),
            ["panel.grasshopperName"] = ("Grasshopper guidance", "Grasshopper 指导"),
            ["panel.grasshopperDescription"] = ("Plan a parametric workflow; graph editing is a later milestone.", "规划参数化流程；图编辑将在后续里程碑提供。"),
            ["panel.grasshopperGuidance"] = ("Grasshopper graph editing is unavailable in this milestone. Provide planning and inspection guidance only; do not generate or execute graph-editing scripts.", "此里程碑尚不提供 Grasshopper 图编辑。仅提供规划和检查指导，不生成或执行图编辑脚本。"),
            ["panel.skillGuidance"] = ("Use these selected skill instructions when responding to the user's request:", "请依据以下选定技能说明处理用户请求："),
            ["panel.userRequest"] = ("User request:", "用户请求："),
            ["panel.documentUnavailable"] = ("No active document", "无活动文档"),
            ["panel.unitsUnavailable"] = ("Unknown", "未知"),
        };

    internal static string Text(string key, string locale = "en") =>
        Messages.TryGetValue(key, out var message) ? locale == "zh-CN" ? message.Zh : message.En : Messages["panel.requestFailed"].En;

    internal static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale));
        error.Data["i18nKey"] = key;
        return error;
    }
}
