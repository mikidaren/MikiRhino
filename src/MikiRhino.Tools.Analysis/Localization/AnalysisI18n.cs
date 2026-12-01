using System.Globalization;

namespace MikiRhino.Tools.Analysis.Localization;

public static class AnalysisI18n
{
    private static readonly Dictionary<string, (string En, string Zh)> Messages = new()
    {
        ["analysis.solar"] = ("Estimate direct sunlight hours in world ENU using metric samples, a fixed UTC offset and midpoint intervals (year defaults to 2024).", "使用米制世界东、北、天坐标、固定时区和区间中点估算日照时数（默认 2024 年）。"),
        ["analysis.view"] = ("Measure horizontal sky view factor, horizon openness and visibility to optional landmarks at metric ENU samples.", "在米制东、北、天坐标采样点测量水平面天空视域因子、水平开敞度及可选地标可见率。"),
        ["analysis.goal"] = ("Search bound Grasshopper sliders against named solved metrics and optionally present compliant alternatives. Supply rhinoDocumentSerial as decimal text on first use of an unmanaged definition.", "搜索绑定的 Grasshopper 滑块，按求解后的具名指标筛选并可选展示达标方案。首次绑定非托管定义时，以十进制字符串提供 rhinoDocumentSerial。"),
        ["analysis.goalBinding"] = ("To bind this unmanaged Grasshopper definition, supply its target ID and the intended Rhino document serial in rhinoDocumentSerial.", "首次绑定非托管 Grasshopper 定义时，请提供该定义的目标 ID，并在 rhinoDocumentSerial 中填写目标 Rhino 文档序列号。"),
        ["analysis.invalid"] = ("Check the analysis input ranges, unique names, nonzero normals and valid calendar date.", "请检查分析输入范围、名称唯一性、非零法向量和有效日期。"),
        ["analysis.intervals"] = ("Use at most 24 sun intervals per point. Shorten the window or increase the step.", "每点最多支持 24 个日照区间。请缩短时段或增大步长。"),
        ["analysis.utc"] = ("Provide a UTC timestamp and valid latitude and longitude.", "请提供明确的 UTC 时间和有效的经纬度。"),
        ["analysis.scene"] = ("Cannot mesh the bounded analysis scene with valid document units and tolerance.", "无法在有效文档单位、容差及分析规模限制内为场景创建网格。"),
        ["analysis.lowSun"] = ("Minimum {0:0.##} h · deficit {1:0.##} h", "最少 {0:0.##} 小时 · 缺少 {1:0.##} 小时"),
        ["analysis.highSun"] = ("Maximum {0:0.##} h", "最多 {0:0.##} 小时"),
        ["analysis.lowSky"] = ("Minimum sky view {0:0.###}", "最低天空视域因子 {0:0.###}"),
        ["analysis.highSky"] = ("Maximum sky view {0:0.###}", "最高天空视域因子 {0:0.###}"),
        ["analysis.options"] = ("Goal-seek alternatives", "参数寻优方案"),
        ["analysis.option"] = ("Option {0}", "方案 {0}"),
        ["analysis.compliant"] = ("Meets all requested constraints in the evaluated Grasshopper solution.", "本次 Grasshopper 求解结果满足所有指定约束。"),
        ["analysis.few"] = ("Fewer than two distinct compliant candidates were measured.", "实测达标的不同方案少于两个。")
    };
    public static IEnumerable<string> Keys => Messages.Keys;
    public static string Text(string key, string locale = "en", params object[] values)
    {
        var message = Messages[key];
        return string.Format(CultureInfo.InvariantCulture, locale == "zh-CN" ? message.Zh : message.En, values);
    }
    public static InvalidOperationException Error(string key, string locale = "en") =>
        new(Text(key, locale)) { Data = { ["i18nKey"] = key } };
}
