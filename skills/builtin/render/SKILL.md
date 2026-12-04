---
id: render-pack
name: Viewport Presentation
nameZh: 视图表现
version: 1.0.0
slashCommand: /render
description: Style the current model view and capture local PNGs from reviewed camera angles.
descriptionZh: 设置当前模型视图的样式，并从已确认的相机角度导出本地 PNG。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["render", "viewport", "project"]
category: presentation
tools: ["project_link_files", "project_query_linked_files", "render_apply_viewport_style", "render_assign_pbr_material", "render_capture_views"]
always_on: false
entryScript: null
parameters:
  type: object
  properties:
    style:
      type: string
      enum: ["clay", "arctic", "diagram-pen", "shaded", "rendered"]
  additionalProperties: false
---

# Viewport presentation / 视图表现

License: MIT. Inspect the active model and verify the bound document serial before choosing a camera. Any reviewed script must use the injected `__rhino_doc__`. Use `render_assign_pbr_material` for native PBR presets on semantic layers or individual objects, preserving independent overrides. Use `render_apply_viewport_style` for a display mode or a camera change, including exact location/target in document units, lensMm and saveNamedView. Rhino Undo restores the previous presentation. 可用 Rhino 撤销恢复先前的显示模式及相机。

Use `project_link_files` only after reviewing the relative path, link ID and role with the user. Query linked models with `project_query_linked_files` for compact local metadata. References remain on disk. 文件路径以已保存模型的项目目录为准。不要上传模型或参考图片。

For `render_capture_views`, review the output directory, filename prefix, pixel dimensions (64–4096 per axis), and ordered list of views. Choose active, a camera preset such as iso-ne or top-plan, or an existing named view. Leave overwrite false unless the user explicitly approves replacing those exact files. Captures restore the original view. Report the relative paths and byte counts returned by the tool. PNG files persist independently of Rhino Undo. 导出前确认路径和视角。只有用户明确批准才可覆盖已有图片；撤销不会删除导出文件。
