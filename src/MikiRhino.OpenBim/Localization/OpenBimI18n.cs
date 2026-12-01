namespace MikiRhino.OpenBim.Localization;
public static class OpenBimI18n
{
    public static string Text(string key, string locale = "en")
    {
        var (en, zh) = key switch
        {
            "openbim.revision" => ("The project revision has changed. Inspect it before applying another edit.", "项目版本已更改，请检查后再编辑。"),
            "openbim.drift" => ("Tracked Rhino geometry differs from the synchronized project.", "跟踪的 Rhino 几何体与同步项目不一致。"),
            "openbim.missing" => ("This document has no synchronized OpenBIM project.", "此文档没有同步的 OpenBIM 项目。"),
            "openbim.geometry" => ("Exact solid construction or readback failed at document tolerance.", "精确实体构造或回读在文档公差范围内失败。"),
            "openbim.apply" => ("Apply a revision-checked OpenBIM project or patch.", "应用经版本检查的 OpenBIM 项目或补丁。"),
            "openbim.inspect" => ("Inspect tracked native objects, solids and through-openings.", "检查跟踪的原生对象、实体和贯穿洞口。"),
            "openbim.catalog" => ("List the project schema and synchronized elements.", "列出项目架构及同步构件。"),
            "openbim.review_spatial" => ("Review the synchronized project's spatial program and circulation.", "审查同步项目的空间指标和交通可达性。"),
            "openbim.disclaimer" => ("Conceptual engineering and design sanity checks only. Statutory building-code, fire-egress and structural certification require qualified review.", "仅供概念工程与设计合理性检查。建筑规范、消防疏散及结构认证须由合格专业人员审查。"),
            _ => ("Invalid OpenBIM project, reference, or patch.", "OpenBIM 项目、引用或补丁无效。")
        };
        return locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? zh : en;
    }
    public static InvalidOperationException Error(string key = "openbim.invalid", string? id = null)
    {
        var error = new InvalidOperationException(Text(key));
        error.Data["i18nKey"] = key;
        if (id != null) error.Data["elementId"] = id;
        return error;
    }
}
