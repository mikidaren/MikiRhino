namespace MikiRhino.Tools.Project.Localization;

public static class ProjectRenderI18n
{
    public static string Text(string key, string locale)
    {
        var words = key switch
        {
            "project_link_files" => ("Add or remove a local project link.", "添加或删除本地项目链接。"),
            "project_query_linked_files" => ("Inspect linked models within a UTF-8 byte budget.", "在 UTF-8 字节预算内检查链接模型。"),
            "render_apply_viewport_style" => ("Apply a display style, preset or explicit camera coordinates, focal length, and optional named view to the active model view.", "为活动模型视图设置显示样式、预设或精确相机坐标、焦距，并可保存命名视图。"),
            "render_assign_pbr_material" => ("Assign an undoable native physically based material to existing layers and/or explicit object IDs; preserve independent object overrides when assigning by layer.", "为现有图层和/或指定对象指派可撤销的原生物理材质；按图层指派时保留对象独立材质覆盖。"),
            "project.invalidMaterial" => ("Check material parameters and existing writable layer/object targets.", "请检查材质参数及现有可写的图层或对象目标。"),
            "render_capture_views" => ("Capture local PNGs from active, preset or named views.", "从活动、预设或命名视图捕获本地 PNG。"),
            "project.invalidPath" => ("Choose a safe relative path inside the saved model’s project directory.", "请选择已保存模型项目目录中的安全相对路径。"),
            "project.invalidManifest" => ("The manifest or link entry is invalid.", "清单或链接条目无效。"),
            "project.captureCancelled" => ("Capture was cancelled. Review the published and retained files.", "捕获已取消。请核实已导出和保留的文件。"),
            "project.targetChanged" => ("The PNG changed during capture. Review the destination before retrying.", "PNG 在捕获期间发生了变化。请先核实目标文件再重试。"),
            "project.exists" => ("The PNG already exists. Review the destination before approving replacement.", "PNG 已存在。请核实目标后批准替换。"),
            "project.invalidCapture" => ("Check the camera, display mode, capture size and output names.", "请检查相机、显示模式、捕获尺寸及输出名称。"),
            "project.readFailed" => ("The linked file is missing or could not be read.", "链接文件缺失或无法读取。"),
            "project.restoreFailed" => ("Rhino could not restore the viewport.", "Rhino 无法恢复视图。"),
            _ => ("The local project or viewport operation failed.", "本地项目或视图操作失败。")
        };
        return locale.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? words.Item2 : words.Item1;
    }
}
