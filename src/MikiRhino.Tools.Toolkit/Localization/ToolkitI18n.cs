using System.Globalization;

namespace MikiRhino.Tools.Toolkit.Localization;

public static class ToolkitI18n
{
    private static readonly Dictionary<string, (string En, string Zh)> Messages = new()
    {
        ["toolkit.panelize"] = ("Generate unthickened panel surfaces, inset mullion frame surfaces and optional space-truss struts on an untrimmed surface. Metre inputs; commit defaults to false (conduit preview).", "在未修剪曲面上生成无厚度面板曲面、内缩幕墙框面与可选网架杆件。长度输入为米；commit 默认为 false（临时预览）。"),
        ["toolkit.audit"] = ("Audit polygon panel planarity using a least-squares plane; report maximum vertex distance in mm and spatial HUD warnings.", "使用最小二乘拟合平面检查多边形面板平整度，报告毫米偏差并显示空间警示。"),
        ["toolkit.explode"] = ("Explode selected objects by level, layer or category with dashed leaders. commit=false previews only; restore=true clears that preview, or restores the last committed explosion when commit=true.", "按标高、图层或类别分解对象并添加虚线引线。commit=false 仅预览；restore=true 清除此预览，commit=true 时恢复最近一次已提交的分解。"),
        ["toolkit.camera"] = ("Set a parallel isometric, military or dimetric camera in the requested quadrant.", "设置指定象限的等轴测、军事轴测或二轴测平行相机。"),
        ["toolkit.clean"] = ("Atomically flatten selected line/polyline curves to Z=0, remove collinear overlaps and close near-closed polylines using metre tolerances.", "原子化将选定直线与折线压平到 Z=0，移除共线重叠段，并按米制公差闭合近闭折线。"),
        ["toolkit.blocks"] = ("Atomically replace translation-equivalent exact geometry with shared block definitions; preserve each instance's attributes.", "将仅平移不同的精确几何原子化替换为共享块定义，并保留各实例属性。"),
        ["toolkit.bom"] = ("Export a measured aggregate BOM to a new CSV or JSON file relative to the saved document workspace. CSV text is formula-neutralized; existing files are never overwritten.", "将实测汇总物料表导出为已保存文档工作区内的新 CSV 或 JSON 文件。CSV 文本防公式注入；不会覆盖已有文件。"),
        ["toolkit.terrain"] = ("Build a native terrain mesh with deterministic 2D Delaunay triangulation from explicit metre points or selected points/contour polylines (at most 10,000 points). Requires explicit mesh intent.", "从明确米制点或选定点与等高折线进行确定性二维 Delaunay 三角化，创建原生地形网格（最多 10,000 点）。须有明确网格需求。"),
        ["toolkit.slice"] = ("Intersect a terrain mesh at exact board-thickness/scale elevations, preview or commit real contour curves and engraved labels nested on physical-size sheets. Model elevations in metres; sheets in mm.", "按板厚与比例计算准确标高，切割地形网格，预览或提交真实轮廓线与雕刻编号，并排布到实际尺寸板材。模型标高为米；板材为毫米。"),
        ["toolkit.invalid"] = ("Toolkit arguments or geometry are invalid.", "工具参数或几何无效。"),
        ["toolkit.limit"] = ("The requested toolkit operation exceeds its geometry limit.", "请求的工具操作超出几何数量限制。"),
        ["toolkit.degenerate"] = ("The input geometry is degenerate or cannot support this operation.", "输入几何退化或无法支持此操作。"),
        ["toolkit.frame"] = ("The frame offset collapses a panel; reduce the offset.", "框架内缩使面板塌缩，请减小偏移。"),
        ["toolkit.sheet"] = ("A contour does not fit on the requested sheet.", "轮廓无法放入指定板材。"),
        ["toolkit.path"] = ("Use a new CSV/JSON file inside the saved document workspace; links and path traversal are not allowed.", "请使用已保存文档工作区中的新 CSV/JSON 文件；不允许链接或路径越界。"),
        ["toolkit.failed"] = ("The native toolkit operation failed validation and was rolled back.", "原生工具操作未通过验证，已回滚。"),
        ["toolkit.stale"] = ("The explosion or its preview changed. Restore requires the unchanged objects and leader geometry from this adapter session.", "分解结果或预览已改变。恢复要求对象与引线保持本会话生成时的状态。"),
        ["toolkit.unsupported"] = ("This operation does not support the selected geometry. Use an untrimmed single surface, polygonal curves, or a mesh as required by the tool.", "此操作不支持所选几何。请按工具要求使用未修剪单曲面、多边形曲线或网格。"),
        ["toolkit.warped"] = ("Panel {0}: {1:0.###} mm deviation", "面板 {0}：偏差 {1:0.###} 毫米"),
        ["toolkit.transaction"] = ("Miki AEC toolkit", "Miki 建筑工具集"),
        ["toolkit.finalization"] = ("Geometry was committed; the viewport refresh failed. Inspect the returned object IDs before retrying.", "几何已提交，但视口刷新失败。重试前请检查返回的对象编号。")
    };
    public static string Text(string key, string locale = "en", params object[] args)
    {
        var message = Messages.TryGetValue(key, out var value) ? (locale == "zh-CN" ? value.Zh : value.En) : key;
        return args.Length == 0 ? message : string.Format(CultureInfo.InvariantCulture, message, args);
    }
    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var error = new InvalidOperationException(Text(key, locale)); error.Data["i18nKey"] = key; return error;
    }
}
