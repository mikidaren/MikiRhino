namespace MikiRhino.Plugin.Host;

internal static class HostMessages
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["host.documentChanged"] = ("The active document changed. Start a new run in the intended document.", "活动文档已更改。请在目标文档中开始新一轮操作。"),
            ["host.uiThreadRequired"] = ("CAD operations must execute on Rhino's UI thread.", "CAD 操作必须在 Rhino 的界面线程执行。"),
            ["host.undoUnavailable"] = ("An isolated undo record could not be started. Finish the current Rhino command and enable undo recording.", "无法开始独立撤销记录。请结束当前 Rhino 命令并启用撤销记录。"),
            ["host.undoOwnershipLost"] = ("The undo record no longer belongs to this run. Further modifications are blocked.", "本轮操作已失去撤销记录所有权，后续修改已阻止。"),
            ["host.undoCleanupFailed"] = ("Rhino could not complete transaction cleanup. Inspect the document before continuing.", "Rhino 未能完成事务清理。请检查文档后再继续。"),
            ["host.transactionActive"] = ("A synchronous CAD transaction is still active. Finish it before opening another transaction.", "同步 CAD 事务仍在执行。请先结束该事务，再开启另一事务。"),
            ["host.objectMissing"] = ("A requested object is no longer available in this document.", "请求的对象已不在此文档中。"),
            ["host.invalidArguments"] = ("Tool arguments do not match the declared schema.", "工具参数与声明的结构不符。"),
            ["host.viewportUnavailable"] = ("No usable viewport is available.", "没有可用的视口。"),
            ["host.captureFailed"] = ("The viewport image could not be captured within the size limit.", "无法在大小限制内捕获视口图像。"),
            ["host.selectionFailed"] = ("Rhino could not select every requested object.", "Rhino 无法选择所有请求的对象。"),
            ["host.pythonUnavailable"] = ("Rhino's Python runtime is unavailable. Install or enable the Rhino Python component.", "Rhino 的 Python 运行时不可用。请安装或启用 Rhino Python 组件。"),
            ["host.explicitDocumentRequired"] = ("Python must use the injected __rhino_doc__. Implicit document APIs and replacement of the binding are not allowed.", "Python 必须使用注入的 __rhino_doc__。不允许隐式文档 API 或替换文档绑定。"),
            ["host.pythonFailed"] = ("Python execution failed; the modeling transaction was rolled back.", "Python 执行失败，建模事务已回滚。"),
            ["host.pythonCleanupFailed"] = ("Python interpreter cleanup failed; the modeling transaction was rolled back.", "Python 解释器清理失败，建模事务已回滚。"),
            ["host.pythonCompleted"] = ("Python executed in the explicitly bound document. Inspect the changed geometry before claiming completion.", "Python 已在显式绑定的文档中执行。请检查变更几何后再声明完成。"),
            ["host.toolFailed"] = ("The CAD tool could not complete. Inspect the document before retrying.", "CAD 工具未能完成。请检查文档后再重试。"),
            ["host.previewGeometry"] = ("Preview geometry is missing or unsupported.", "预览几何缺失或不受支持。"),
            ["host.transactionTitle"] = ("MikiRhino CAD batch", "MikiRhino CAD 批次")
        };

    public static string Text(string key, string locale = "en") =>
        Messages.TryGetValue(key, out var value) ? locale == "zh-CN" ? value.Zh : value.En
            : key.StartsWith("sync.", StringComparison.Ordinal) ? MikiRhino.Tools.Sync.SyncMessages.Text(key, locale)
            : MikiRhino.Host.Abstractions.Localization.HostI18n.Text(key, locale);

    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var exception = new InvalidOperationException(Text(key, locale));
        exception.Data["i18nKey"] = key;
        return exception;
    }
}
