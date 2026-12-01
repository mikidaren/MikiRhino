---
id: cad-clean
name: CAD Cleanup and Bill of Materials
nameZh: CAD 清理与物料清单
version: 1.0.0
slashCommand: /cad-clean
description: Flatten drafting curves to Z=0, remove collinear overlaps, close near-open polylines, share identical geometry as blocks and export formula-safe CSV/JSON schedules.
descriptionZh: 将制图曲线压平到 Z=0，移除共线重叠，闭合近闭折线，将相同几何转换为共享块，导出防公式注入 CSV/JSON 清单。
category: documentation
tools: [toolkit_clean_cad_curves, toolkit_deduplicate_blocks, toolkit_export_bom]
always_on: false
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: [cad, dwg, cleanup, duplicates, blocks, bom, schedule, elefront, 清理, 重线, 压平, 闭合, 块, 物料, 清单]
entryScript: null
parameters:
  type: object
  properties: {}
  additionalProperties: false
---

# CAD Cleanup and BOM / CAD 清理与物料清单

License: MIT. Inspect the selected targets, units and absolute tolerance before editing. Obtain explicit destructive-change approval for flattening, removing curves or replacing objects with blocks. Automatic execution cannot bypass that approval. Never widen an explicit object selection silently.

`toolkit_clean_cad_curves` takes `objectIds`, `toleranceM` and `closeToleranceM`. It supports lines and polylines, projects all vertices to world Z=0, subtracts coincident/partially overlapping collinear spans and snaps a closing endpoint only when its gap is within the closing tolerance. Inputs and tolerances use metres. The overlap tolerance must be at least the active document tolerance; the closing tolerance must be at least the overlap tolerance. Circles, arcs and freeform curves require a separate agreed conversion; this tool does not silently polygonize them. Source order is deterministic. Keep the first surviving fragment in place; new fragments retain source attributes. A fully duplicated source may be deleted. Report the returned counts and inspect all modified/created IDs.

`toolkit_deduplicate_blocks` replaces translation-equivalent exact geometry with instances of shared native block definitions. Canonical signatures identify candidates; full native geometry equality prevents merging merely similar bounding boxes or quantization collisions. Instance attributes are preserved. Existing instances are not recursively re-blocked. The tool uses one atomic undo batch and reports definition IDs, created instance IDs and removed originals. Reuse returned IDs for later work.

`toolkit_export_bom` is read-only for CAD geometry and exports a new file. Supply explicit `objectIds` and `relativePath` ending in `.csv` or `.json`. The workspace is the saved Rhino document's directory; parent folders must already exist. Traversal, absolute paths, symlinks, reparse points and existing destinations are rejected. Save the document first if it lacks a workspace. Choose a new filename instead of overwriting a report.

BOM groups by key, category, layer, level and material. Counts and measured lengths/areas/solid volumes are aggregated in metres, square metres and cubic metres. Unknown or inapplicable measurements remain blank/null; never report them as measured zero. Curves have length; planar closed curves can have area; solid geometry can have volume. Block measurements inspect transformed members. CSV follows RFC-4180 quoting and prefixes dangerous spreadsheet formula text (`=`, `+`, `-`, `@`, tab and carriage return, including hidden leading whitespace) with an apostrophe. JSON retains the source text as data. File publication is outside Rhino Undo and never modifies document geometry.

## 中文操作要点

先确认范围、单位、公差，并明确批准压平、删重及块替换等破坏性变更。直线和折线可直接清理；其他曲线不自动离散化。所有长度公差以米为单位，清理结果需要按对象编号复核。

共享块根据完整几何匹配，不以包围盒相似代替形状一致。每个实例保留原属性。清理与块替换均为独立原子撤销批次。

物料表写入已保存 Rhino 文件所在目录内的新 CSV/JSON 文件，拒绝越界、链接与覆盖。长度、面积和实体体积分别采用米、平方米和立方米，未测得或不适用的值保留为空。CSV 对危险公式文本加前导单引号，并正确转义逗号、引号和换行。文件导出不属于 Rhino 几何撤销。
