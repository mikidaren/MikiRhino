namespace MikiRhino.Tools.Sync;

public static class SyncMessages
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>
    {
        ["sync.tool.syncAudit"] = ("Audit the bound scene for empty layers, geometry defects, unnamed or tiny objects, and exact duplicate block candidates without editing it.", "只读审查绑定场景中的空图层、几何缺陷、未命名或微小对象及精确重复图块候选。"),
        ["sync.tool.syncPlan"] = ("Preview a deterministic cleanup plan using clean, aia, or iso13567 naming conventions. Preserve protected layers and return the scene-bound planHash for approval.", "按 clean、aia 或 iso13567 命名惯例预览确定性整理方案，保留受保护图层，返回与场景绑定的 planHash 以供批准。"),
        ["sync.tool.syncApply"] = ("Apply the exact issued planHash only if the document still matches. Layer deletion and block consolidation require explicit destructive approval, including in YOLO mode, and one atomic undo transaction.", "仅当文档仍匹配时应用已生成的精确 planHash。图层删除及图块合并必须获得显式破坏性操作批准（包括 YOLO 模式），并在一个原子撤销事务中执行。"),
        ["sync.tool.syncGfa"] = ("Measure horizontal floor footprints in square metres, grouped by metre elevation bands. Filters use * and ? wildcards; otherwise floor/slab role hints define scope. Closed solids never contribute their total surface area.", "以平方米测量水平楼板投影，按米制标高分带汇总。筛选支持 * 和 ?；无筛选时使用 floor/slab 角色提示。闭合实体总表面积不计为建筑面积。"),
        ["sync.tool.syncWwr"] = ("Measure oriented wall and glazing surfaces in square metres. By default wall outer boundaries supply gross facade area including all openings; wallAreaIncludesGlazing=false instead uses trimmed opaque wall area plus glazing. Report N/E/S/W/Roof ratios and optional red violation highlights.", "以平方米测量定向墙体与玻璃曲面。默认墙体外边界提供含所有洞口的立面总面积；wallAreaIncludesGlazing=false 则使用修剪后的不透明墙面面积加玻璃面积。报告 N/E/S/W/Roof 窗墙比，并可用红色高亮超标对象。"),
        ["sync.invalidRule"] = ("Choose the clean, aia, or iso13567 naming preset.", "请选择 clean、aia 或 iso13567 命名预设。"),
        ["sync.invalidMetricRequest"] = ("Metric thresholds and level bands must be finite and within their declared ranges.", "指标阈值及楼层分带必须为有限值，并在规定范围内。"),
        ["sync.stalePlan"] = ("The cleanup plan is missing, changed, or no longer matches the bound document. Evaluate a new plan.", "整理方案缺失、已更改或与绑定文档不再一致。请重新评估方案。"),
        ["sync.applyFailed"] = ("Cleanup or its readback failed. The current cleanup transaction was rolled back.", "整理或其回读验证失败，本次整理事务已回滚。"),
        ["sync.transactionTitle"] = ("MikiRhino layer and block cleanup", "MikiRhino 图层与图块整理"),
        ["sync.metrics.unsupportedUnits"] = ("The document length unit has no supported conversion to metres; area is unknown.", "当前文档长度单位无法可靠换算为米，面积未知。"),
        ["sync.metrics.ambiguousArea"] = ("Both SI and document area were supplied; the measurement was excluded.", "同时提供了平方米及文档单位面积，已排除此测量。"),
        ["sync.metrics.invalidArea"] = ("Area is missing, negative, or nonfinite; the measurement was excluded.", "面积缺失、为负或非有限值，已排除此测量。"),
        ["sync.metrics.invalidGeometry"] = ("Invalid geometry cannot supply a verified metric.", "无效几何无法提供经过验证的指标。"),
        ["sync.metrics.missingElevation"] = ("A finite floor elevation is required for level grouping.", "楼层分组需要有限的楼板标高。"),
        ["sync.metrics.overflow"] = ("The metric exceeds the finite numeric range and is unknown.", "指标超出有限数值范围，结果未知。"),
        ["sync.metrics.orientationUnknown"] = ("A finite nonzero facade normal or a valid N/E/S/W/Roof hint is required.", "需要有限非零立面法向量或有效的 N/E/S/W/Roof 朝向提示。"),
        ["sync.metrics.unknownRole"] = ("The surface has no unambiguous wall or glazing role.", "此曲面没有明确的墙体或玻璃角色。"),
        ["sync.metrics.missingWall"] = ("Glazing has no measured wall in this orientation; its ratio is unknown.", "此朝向的玻璃缺少对应墙体面积，窗墙比未知。"),
        ["sync.metrics.glazingExceedsWall"] = ("Glazing area exceeds the gross facade area; inspect scope and overlapping surfaces.", "玻璃面积大于立面总面积，请检查统计范围及重叠曲面。"),
        ["sync.metrics.unsupportedGeometry"] = ("This object has no verified planar footprint or facade measurement.", "此对象无法提供经过验证的平面投影或立面测量。"),
        ["sync.metrics.ambiguousFacade"] = ("A closed or multi-facing solid requires an explicit outward facade orientation; no arbitrary face was chosen.", "闭合或多朝向实体需要显式外立面朝向，未任意选择表面。"),
        ["sync.metrics.conflictingRole"] = ("Conflicting wall and glazing filters exclude this object.", "墙体与玻璃筛选条件冲突，已排除此对象。"),
        ["sync.metrics.noFloors"] = ("No verified floor footprints were available in the requested scope.", "所选范围内没有经过验证的楼板投影。")
    };

    public static string Text(string key, string locale = "en") => Messages.TryGetValue(key, out var value)
        ? locale == "zh-CN" ? value.Zh : value.En : key;
    public static Models.MetricWarning Warning(string key, string locale = "en", Guid? id = null) => new(key, Text(key, locale), id);
}
