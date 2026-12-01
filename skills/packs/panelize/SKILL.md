---
id: panelize
name: Facade Panelization
nameZh: 幕墙面板划分
version: 1.0.0
slashCommand: /panelize
description: Quad, diagrid, hexagonal, staggered and space-truss facade grids, inset mullion frames, and millimetre planarity audits with spatial warnings.
descriptionZh: 四边形、菱形三角、六边形、错缝与空间网架幕墙划分，内缩框架及毫米级平整度空间警示。
category: architecture
tools: [toolkit_panelize_surface, toolkit_audit_panel_planarity]
always_on: false
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: [facade, panel, panelization, mullion, lunchbox, planarity, 幕墙, 面板, 划分, 网架, 平整度]
entryScript: null
parameters:
  type: object
  properties: {}
  additionalProperties: false
---

# Facade Panelization / 幕墙划分

License: MIT. Native deterministic toolkit; loading this guidance never edits geometry.

Inspect document units, absolute tolerance, selection and exact surface geometry first. Establish and approve the architectural basis and grid dimensions before committing. Supply one untrimmed, open single surface object, `uCount` and `vCount` (1–80); the generated panel count must stay at or below 4,000, including clipped boundary cells. Trimmed faces, periodic surfaces, poles and degenerate cells require a suitable source surface first. Do not silently remove trims or replace the source.

Call `toolkit_panelize_surface` with `commit: false` first. `pattern` accepts `Quad`, `Diagrid` (alternating triangular diagonals), `Hexagonal` (clipped tessellation), `Staggered`, or `SpaceTruss`. Geometry inputs `frameOffsetM` and `trussDepthM` are metres. A positive frame offset produces constant edge insets in each fitted panel plane; an offset that collapses a cell is rejected. Space trusses add corner-to-apex struts below the oriented fitted plane. Document units remain unchanged.

The native deliverable is unthickened native Brep panel surfaces, optional inset mullion frame strips/loops and truss lines. Triangles are planar, quads use corner-defined bilinear surfaces, and warped hexagons use joined triangular facets. These are surface geometry without fabricated thickness. Review the preview and reported `representation`, count and warning positions. To create solid panels later, agree on thickness, material and joint details and use separate exact geometry tools.

`maxDeviationMm` defaults to 5 mm. The audit reports the maximum absolute vertex distance to each least-squares fitted plane, measured in millimetres. It measures the sampled polygon vertices, not the whole curved patch. Warped panels receive spatial HUD warnings; the complete count remains in the report even when the viewport limits visible callouts. `toolkit_audit_panel_planarity` audits existing polygonal panel curves or Brep boundaries without changing them.

After approval, repeat the evaluated parameters with `commit: true`. This runs through the normal SafetyGate and one atomic undo batch. Read the returned geometry evidence, then inspect created object IDs. Never infer closure, material thickness or planarity from viewport appearance alone.

## 中文操作要点

先读取单位、公差与曲面几何，确认建筑依据和网格尺寸，再使用 `commit: false` 预览。长度参数以米为单位，平整度阈值以毫米为单位；不要修改文档单位。输入为未修剪、开放的单曲面，最多生成 4,000 个面板。

输出是原生无厚度面板曲面、内缩幕墙框面与框线及网架杆件；扭曲六边形采用拼接三角曲面。平整度为多边形顶点到最小二乘拟合平面的最大距离；它不代表整片曲面的制造误差。检查空间警示和报告后，批准并使用 `commit: true` 提交。提交受审批控制并支持单次原子撤销，完成后通过对象编号复核几何。
