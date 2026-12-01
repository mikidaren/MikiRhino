namespace MikiRhino.Tools.Project.Localization;

public static class ProjectRenderI18n
{
    public static string Text(string key, string locale)
    {
        var words = key switch
        {
            "project_link_files" => ("Add or remove a local project link.", "添加或删除本地项目链接。"),
            "project_query_linked_files" => ("Inspect linked models within a UTF-8 byte budget.", "在 UTF-8 字节预算内检查链接模型。"),
            "render_apply_viewport_style" => ("Apply a presentation style or camera to the active model view.", "为活动模型视图应用显示样式或相机。"),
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
