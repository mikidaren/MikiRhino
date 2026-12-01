namespace MikiRhino.Host.Abstractions.Localization;

public static class HostI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>
    {
        ["host.mutation.invalidDocument"] = ("A nonzero document identity is required for mutation tracking.", "变更跟踪需要非零文档标识。"),
        ["host.mutation.disposed"] = ("Document mutation tracking has ended.", "文档变更跟踪已结束。"),
        ["host.mutation.activeScope"] = ("Finish the active host mutation before evaluating a preview.", "请先结束宿主变更，再评估预览。"),
        ["host.mutation.stale"] = ("The document changed after preview evaluation. Evaluate it again before applying changes.", "文档在预览评估后已更改。应用变更前请重新评估。"),
        ["host.mutation.noPreview"] = ("No evaluated preview is active.", "没有正在使用的已评估预览。"),
        ["host.pythonSkill.unsafePath"] = ("The Python skill entry must be an existing regular file inside its validated skill directory.", "Python 技能入口必须是已验证技能目录中的现有常规文件。"),
        ["host.pythonSkill.invalidScript"] = ("The Python skill must contain nonempty UTF-8 text within the script size limit.", "Python 技能必须包含大小限制内的非空 UTF-8 文本。"),
        ["host.pythonSkill.invalidArguments"] = ("Python skill arguments must be a bounded JSON object with unique property names.", "Python 技能参数必须是大小受限且属性名唯一的 JSON 对象。"),
        ["host.pythonSkill.readOnlyMutation"] = ("The read-only Python skill attempted to modify the document. Its transaction was rolled back.", "只读 Python 技能尝试修改文档，其事务已回滚。"),
        ["host.pythonSkill.timeLimit"] = ("Python execution exceeded its synchronous time limit. Its transaction was rolled back.", "Python 执行超过同步时间限制，其事务已回滚。"),
        ["host.transaction.state"] = ("The transaction is not in a valid state for this operation.", "事务状态不允许此操作。"),
        ["host.transaction.cleanup"] = ("The transaction failed and its rollback also failed.", "事务失败，回滚也未成功。"),
        ["host.preview.invalid"] = ("The preview contains an invalid object or operation.", "预览包含无效对象或操作。"),
        ["host.bridge.invalid"] = ("The panel message is invalid or unsupported.", "面板消息无效或不受支持。"),
        ["host.tool.scene"] = ("Read the bound document units, tolerance, active viewport, layer count and selection count.", "读取绑定文档的单位、公差、活动视口、图层数和选择数。"),
        ["host.tool.layers"] = ("List document layers without changing their identity or properties.", "列出文档图层，保留其标识和属性。"),
        ["host.tool.objects"] = ("Read object identities, geometry types, layers and exact bounding boxes.", "读取对象标识、几何类型、图层和精确包围盒。"),
        ["host.tool.selected"] = ("Read selected object identities and geometry summaries.", "读取选中对象标识和几何摘要。"),
        ["host.tool.inspect"] = ("Inspect exact geometry validity, closure, dimensions and available area/volume in document units.", "检查精确几何的有效性、闭合性、尺寸及文档单位下可用的面积或体积。"),
        ["host.tool.select"] = ("Select existing objects without modifying model geometry.", "选择已有对象，不修改模型几何。"),
        ["host.tool.highlight"] = ("Temporarily highlight existing objects without modifying model geometry.", "临时高亮已有对象，不修改模型几何。"),
        ["host.tool.capture"] = ("Capture the bound document active viewport as a PNG image.", "将绑定文档的活动视口捕获为 PNG 图像。"),
        ["host.tool.python"] = ("Execute reviewed Python using the explicitly injected __rhino_doc__. Never use scriptcontext.doc or implicit rhinoscriptsyntax document state. Requires explicit destructive-change approval and an atomic undo transaction.", "使用显式注入的 __rhino_doc__ 执行已审核 Python。禁止 scriptcontext.doc 或 rhinoscriptsyntax 隐式文档状态。必须获得破坏性更改批准并使用原子撤销事务。")
    };

    public static string Text(string key, string locale = "en") => Messages.TryGetValue(key, out var text) ? locale == "zh-CN" ? text.Zh : text.En : key;
    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale));
        error.Data["i18nKey"] = key;
        return error;
    }
}
