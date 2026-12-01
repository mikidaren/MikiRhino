---
id: diagram
name: Exploded Axon and Presentation Views
nameZh: 分解轴测与展示视图
version: 1.0.0
slashCommand: /diagram
description: Exploded axonometric diagrams grouped by elevation, layer or category, dashed leaders, reversible previews, committed restoration and parallel camera presets.
descriptionZh: 按标高、图层或类别生成分解轴测图，支持虚线引线、可恢复预览、提交恢复及平行轴测相机。
category: presentation
tools: [toolkit_exploded_axon, toolkit_set_axon_camera]
always_on: false
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: [diagram, axonometric, exploded, isometric, military, dimetric, 分解, 爆炸图, 轴测, 表达, 展示]
entryScript: null
parameters:
  type: object
  properties: {}
  additionalProperties: false
---

# Exploded Axon / 分解轴测

License: MIT. Discover the intended objects and grouping before editing. Preserve all original object identifiers and attributes during explosion. Architectural scale and displacement assumptions require an approved design basis.

`toolkit_exploded_axon` accepts explicit `objectIds`, `groupBy: LevelZ|Layer|Category`, `direction: VerticalZ|Triaxial`, `distanceM` and `levelToleranceM`. Level buckets are based on object bounding-box centres, ordered by elevation; tolerance buckets never chain indefinitely across adjacent levels. Layer/category groups are ordered by average elevation and then their stable text key. Category reads `miki:category`, then `category`, then native object type. The first group remains in place; each later group receives a progressively larger displacement. Triaxial offsets act along all three world axes. Leaders are actual separated line segments in preview and commit.

Default to `commit: false` (or `previewOnly: true`). These are temporary conduit copies and leave the document untouched. Preview originals remain visible, so the translucent comparison is not an isolated final rendering. `restore: true, commit: false` clears this adapter's current explosion preview; it cannot erase another tool's preview or restore committed geometry. Do not describe preview clearing as an undo operation.

After review and approval, set `commit: true`. Objects are replaced in place and leaders added within one atomic undo batch. `previewOnly: true` and `commit: true` are conflicting and rejected. A committed explosion can be restored with `restore: true, commit: true` during the same adapter session. Restoration verifies each object's geometry and attributes, all leaders and document units, restores the exact saved native geometry, deletes only its own unchanged leaders and creates a new atomic undo record. If a target or leader changed, use normal Rhino Undo or re-evaluate the scene; never overwrite the newer geometry. Restore the current committed explosion before creating another committed one.

`toolkit_set_axon_camera` is read-only with respect to geometry. Choose `preset: Isometric|Military|Dimetric` and `quadrant: Northeast|Southeast|Southwest|Northwest`; optional `targetM` and `distanceM` use metres. Cameras use parallel projection. Military uses a 45-degree elevation with vertical projection scale √2, preserving plan-axis lengths and orthogonality. Other presets reset projection scale to 1; isometric gives equal axis foreshortening. Camera navigation does not invalidate geometric previews.

Read back affected IDs after a commit or restore. Capture the viewport only after selecting the intended camera; do not claim a saved image without using an export tool.

## 中文操作要点

明确对象范围和分组方式后，先进行临时预览。标高分组依据对象包围盒中心，位移与公差均以米为单位。原对象保留可见，预览显示分解后的副本与虚线引线。

`restore: true, commit: false` 仅清除本工具当前预览。已提交分解的恢复需要 `restore: true, commit: true`，并在同一会话中验证对象、属性、引线和单位未改变。恢复保留原对象编号，受审批和原子撤销保护。若对象已变更，请重新核查或使用 Rhino 撤销，不要覆盖后续编辑。

等轴测、军事轴测和二轴测相机均使用平行投影。相机操作不修改模型。提交或恢复后依据对象编号读取实际几何证据。
