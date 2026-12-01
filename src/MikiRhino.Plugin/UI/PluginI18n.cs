namespace MikiRhino.Plugin.UI;

internal static class PluginI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["panel.undoUnavailable"] = ("The last turn can no longer be undone safely. Review Rhino's undo history; the document or its undo records changed.", "无法安全撤销上一回合。文档或撤销记录已经改变，请检查 Rhino 的撤销历史。"),
            ["panel.undoCompleted"] = ("All committed batches from the last completed turn were undone. The next turn will re-evaluate the document.", "上一完成回合的全部已提交批次已撤销。下一回合将重新评估文档。"),
            ["panel.undoIncomplete"] = ("Undo stopped before all batches were reversed. Some batches may remain. Review the document and Rhino's undo history before continuing.", "撤销在全部批次完成前停止，部分批次可能仍保留。请检查文档及 Rhino 的撤销历史后再继续。"),
            ["panel.skillsReloaded"] = ("Skills reloaded. The next turn starts with fresh model context and the updated skill catalog.", "技能已重新加载。下一回合将使用新的模型上下文和更新后的技能目录。"),
            ["panel.historySaveFailed"] = ("The conversation summary could not be saved. The current conversation is still available in this panel.", "无法保存对话摘要。当前对话仍可在此面板查看。"),
            ["panel.title"] = ("MikiRhino", "MikiRhino"),
            ["panel.missingBundle"] = ("Build the panel with npm ci && npm run build in ui/, then rebuild the plugin.", "请在 ui/ 中运行 npm ci && npm run build，然后重新构建插件。"),
            ["panel.transportUnavailable"] = ("The native WebView2 message channel is unavailable. Update or repair the Rhino WebView2 installation, then reopen this panel.", "原生 WebView2 消息通道不可用。请更新或修复 Rhino 的 WebView2 安装，然后重新打开面板。"),
            ["panel.requestFailed"] = ("The request could not be completed. Check the selected document and provider settings.", "请求未能完成。请检查当前文档和提供方设置。"),
            ["panel.noDocument"] = ("Open a Rhino document before starting a modeling turn.", "请先打开 Rhino 文档，再开始建模回合。"),
            ["panel.busy"] = ("Stop the current turn before changing settings or starting another conversation.", "请先停止当前回合，再更改设置或开始另一段对话。"),
            ["panel.newChatRequired"] = ("Start a new chat to re-evaluate the document after an external edit, document switch or interrupted turn.", "外部编辑、文档切换或回合中断后，请新建对话重新评估文档。"),
            ["panel.interrupted"] = ("The turn stopped before completion. Earlier committed CAD batches remain in the document; review them and the undo history, then start a new chat.", "回合在完成前停止。此前已提交的 CAD 批次仍保留在文档中；请检查这些修改及撤销历史，然后新建对话。"),
            ["panel.previewStale"] = ("The document changed outside this run. The preview and pending approvals are invalid. Earlier committed batches and your manual edits remain; start a new chat to re-evaluate the document.", "文档在本轮操作之外发生变化，预览和待处理审批已失效。此前已提交的批次及您的手工修改均保留；请新建对话重新评估文档。"),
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
