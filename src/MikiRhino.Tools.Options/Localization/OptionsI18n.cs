namespace MikiRhino.Tools.Options.Localization;

public static class OptionsI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["options.invalid"] = ("Provide 2–4 uniquely identified options A–D with finite metrics, valid source references, and PNG thumbnails no larger than 1 MB.", "请提供 2–4 个标识唯一的 A–D 方案、有限指标、有效来源引用，以及不超过 1 MB 的 PNG 缩略图。"),
        ["options.missing"] = ("This option set is unavailable. Present a new comparison.", "此方案集不可用。请重新生成对比。"),
        ["options.resolved"] = ("This comparison is locked because it has already been committed, discarded, or invalidated.", "此对比已提交、放弃或失效，现已锁定。"),
        ["options.stale"] = ("The Rhino document or Grasshopper definition changed. Present a fresh comparison before applying an option.", "Rhino 文档或 Grasshopper 定义已变化。请重新生成对比后再应用方案。"),
        ["options.previewRequired"] = ("Preview the selected option before committing it.", "请先预览所选方案，再提交。"),
        ["options.failed"] = ("The option operation failed. Existing source geometry is preserved.", "方案操作失败，已有来源几何已保留。"),
        ["options.finalization"] = ("The option was committed, but preview cleanup or notification failed. Inspect the document before continuing.", "方案已提交，但预览清理或通知失败。请检查文档后再继续。"),
        ["options.limit"] = ("Resolve an existing comparison before presenting another option set.", "请先完成当前对比，再创建新的方案集。"),
        ["options.transaction"] = ("Commit design option", "提交设计方案"),
        ["options.commitTitle"] = ("Commit the selected design option", "提交所选设计方案"),
        ["options.present.description"] = ("Present 2–4 design options A–D. Host issues immutable option IDs. Metrics are supplied comparison values. For Rhino geometry, reference existing objects; previews duplicate them in a conduit and commit duplicates the winner, preserving every source object. GH variants must target one live definition and use matching slider keys. Use returned set/option IDs to preview then commit.", "展示 2–4 个 A–D 设计方案，由宿主生成不可变方案标识。指标为提供的对比值。Rhino 几何引用已有对象，预览使用显示管线副本，提交复制获选方案并保留全部来源对象。GH 方案须面向同一实时定义并使用一致滑块键。使用返回标识进行预览后提交。"),
        ["options.preview.description"] = ("Preview an option without persistent Rhino/GH edits. Validates document and source revisions; GH evaluation is rolled back before displaying copied results.", "预览方案且不保留 Rhino/GH 修改。校验文档与来源版本；GH 求解回滚后显示结果副本。"),
        ["options.commit.description"] = ("Commit the currently previewed winner after explicit destructive-change approval in one atomic Rhino undo batch. Clear transient option copies and lock the comparison.", "明确批准更改后，以一个原子 Rhino 撤销批次提交当前预览的获选方案，清除临时方案副本并锁定对比。"),
        ["options.discard.description"] = ("Discard the comparison and release all transient preview copies. Rhino source objects and original GH parameters remain unchanged.", "放弃对比并释放全部临时预览副本。Rhino 来源对象与原始 GH 参数保持不变。")
    };
    public static string Text(string key, string locale = "en") => Messages.TryGetValue(key, out var value) ? locale == "zh-CN" ? value.Zh : value.En : key;
    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale)); error.Data["i18nKey"] = key; return error;
    }
}
