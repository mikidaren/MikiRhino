namespace MikiRhino.Tools.Project.Localization;

public static class ProjectRenderI18n
{
    public static string Text(string key, string locale)
    {
        var words = key switch
        {
            "project_brain_initialize" => ("Initialize a local project for the current saved model and explicitly listed relative .3dm files. Follows the active approval mode; never infer membership from a shared folder.", "为当前已保存模型和明确列出的相对 .3dm 文件初始化本地项目。遵循当前审批模式，不根据同一目录推断成员关系。"),
            "project_brain_add_documents" => ("Explicitly add existing relative model files to this project using its current ID and revision. Follows the active approval mode.", "使用当前项目 ID 和版本明确添加已有相对模型文件，遵循当前审批模式。"),
            "project_brain_record" => ("Record a source-linked requirement, assumption or confirmed decision under the active approval mode. Record confirmed facts only when the user actually confirmed them; otherwise record an assumption. Query first for the project ID/revision. Use the same stable key and explicit superseded IDs to resolve conflicts. Never claim an AI assertion is a computed observation.", "按当前审批模式记录带来源的要求、假设或决策。仅将用户确实确认的内容标记为已确认，否则记录为假设。先查询项目 ID 和版本；使用相同稳定键及明确替代的条目 ID 处理冲突，不得将 AI 推断称为计算结果。"),
            "project_brain_query" => ("Read current project knowledge for this explicitly bound document, with all active confirmed requirements and decisions, conflict keys, and relevant assumptions under a byte budget. Query before using project requirements.", "在字节预算内读取当前明确绑定文档的项目知识，包括全部生效的已确认要求与决策、冲突键及相关假设。使用项目要求前先查询。"),
            "project_brain_verify" => ("Evaluate all active structured project contracts. Supply actual measurements using metric keys max_height_m, floor_height_m, floor_count, max_far, max_coverage_ratio (ratio, not percent), min_clearance_m, or custom:<entry key>. Optional explicit objectIds measure their combined vertical extent in metres instead of supplied max_height_m. Use actual readback, not desired values; missing metrics are UNMEASURED. A FAIL or UNMEASURED report cannot certify compliance.", "确定性校验全部生效的结构化项目契约。传入实际测量指标：max_height_m、floor_height_m、floor_count、max_far、max_coverage_ratio（比例而非百分比）、min_clearance_m 或 custom:<条目键>。可明确指定 objectIds 原生测量其整体竖向尺寸（米），不得同时传入 max_height_m。必须使用真实读回而非目标值；缺测为 UNMEASURED，FAIL 或 UNMEASURED 不得认定合规。"),
            "project.brainInvalidMetric" => ("Invalid, duplicate or unsupported metric. Check the metric key, units and finite value.", "指标无效、重复或不受支持，请检查指标键、单位及有限数值。"),
            "project.brainMeasure" => ("Obtain the actual value from a native measurement or verified readback.", "通过原生测量或已验证读回获取实际值。"),
            "project.brainPass" => ("No correction required for this comparison.", "该数值比较无需修正。"),
            "project.brainReduce" => ("Reduce the measured value to satisfy the specified upper bound, then measure again.", "降低实际测量值以满足指定上限，然后重新测量。"),
            "project.brainIncrease" => ("Increase the measured value to satisfy the specified lower bound, then measure again.", "提高实际测量值以满足指定下限，然后重新测量。"),
            "project.brainMatch" => ("Adjust the design to match the specified value, then measure again.", "调整设计以满足指定数值，然后重新测量。"),
            "project.brainAlreadyBound" => ("A project boundary already exists. Inspect membership before creating or adding documents.", "已存在项目边界，请先检查成员关系再创建或添加文件。"),
            "project.brainNotBound" => ("This saved document is not an explicitly registered project member.", "当前已保存文档尚未明确登记为项目成员。"),
            "project.brainStale" => ("Project ID or revision changed. Query current project knowledge and retry under the active approval mode.", "项目 ID 或版本已变化。请查询当前知识并按当前审批模式重试。"),
            "project.brainInvalid" => ("Project knowledge, source, membership or supersession is invalid. Review the local project manifest.", "项目知识、来源、成员关系或替代关系无效，请核对本地项目清单。"),
            "project.brainBudget" => ("The requested context budget cannot contain all confirmed project requirements. Increase the budget; none were silently omitted.", "请求的上下文预算不足以容纳全部已确认项目要求，请增加预算；没有静默省略任何要求。"),
            "project.brainUnverified" => ("Computed observations require verified native readback; model assertions cannot create them.", "计算结果必须来自已验证的原生读回，不能由模型推断创建。"),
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
