namespace MikiRhino.Tools.Ifc.Localization;

public static class IfcI18n
{
    private static readonly IReadOnlyDictionary<string, (string En, string Zh)> Messages = new Dictionary<string, (string, string)>
    {
        ["ifc.runtimeMissing"] = ("Install a verified external OCC-only IFC runtime to enable IFC export.", "安装经过验证的外部 OCC-only IFC 运行时以启用导出。"),
        ["ifc.runtimeInvalid"] = ("The external IFC runtime failed its manifest, license, or file-integrity check.", "外部 IFC 运行时未通过清单、许可或文件完整性校验。"),
        ["ifc.runtimeReady"] = ("The external OCC-only IFC runtime passed provenance checks.", "外部 OCC-only IFC 运行时已通过来源校验。"),
        ["ifc.invalidPath"] = ("Choose an absolute local .ifc path in an existing directory, without links or traversal.", "请选择现有目录中的本地绝对 .ifc 路径，不可包含链接或路径穿越。"),
        ["ifc.overwriteDenied"] = ("The IFC file exists. Explicit approval of overwrite=true is required for this destination.", "IFC 文件已存在。必须明确批准对此目标执行 overwrite=true。"),
        ["ifc.targetChanged"] = ("The destination changed during export. The competing file was preserved.", "导出期间目标发生变化。已保留并发文件。"),
        ["ifc.undoOpen"] = ("Finish the current Undo transaction before exporting IFC.", "请先结束当前撤销事务，再导出 IFC。"),
        ["ifc.workerFailed"] = ("The isolated IFC worker failed. No verified IFC was published.", "隔离 IFC 工作进程失败，未发布经核验的 IFC。"),
        ["ifc.workerTimeout"] = ("The IFC worker exceeded its time limit and was stopped.", "IFC 工作进程超时，已停止。"),
        ["ifc.readbackInvalid"] = ("IFC4 semantic or geometry readback did not pass.", "IFC4 语义或几何回读未通过。"),
        ["ifc.geometryFailed"] = ("OCC could not verify the exported solid geometry.", "OCC 无法核验导出的实体几何。"),
        ["ifc.semanticFailed"] = ("The exported IFC entities do not match the project.", "导出的 IFC 实体与项目不一致。"),
        ["ifc.cleanupFailed"] = ("Temporary IFC export files could not be removed. The export result is retained below.", "无法删除 IFC 导出的临时文件。下方保留导出结果。"),
        ["ifc.exportTool"] = ("Export the synchronized OpenBIM project as IFC4 using an external provenance-verified OCC-only runtime. Explicit approval is required even in YOLO mode. Refuse model drift, an open Undo transaction, and unapproved overwrite. File writes are outside CAD Undo.", "使用经来源核验的外部 OCC-only 运行时将同步 OpenBIM 项目导出为 IFC4。YOLO 模式下仍须明确批准。拒绝模型漂移、未结束的撤销事务和未经批准的覆盖。文件写入不属于 CAD 撤销范围。")
    };

    public static string Text(string key, string locale = "en") => Messages.TryGetValue(key, out var value)
        ? locale == "zh-CN" ? value.Zh : value.En : key;
    public static InvalidOperationException Error(string key, string locale = "en")
    {
        var exception = new InvalidOperationException(Text(key, locale));
        exception.Data["i18nKey"] = key;
        return exception;
    }
}
