---
id: terrain
name: Terrain and Laser-Cut Model Slices
nameZh: 地形与激光切割模型切片
version: 1.0.0
slashCommand: /terrain
description: Deterministic Delaunay terrain meshes from points/contours and real scaled contour layers with engraved IDs and non-overlapping laser sheet nesting.
descriptionZh: 从点与等高线构建确定性 Delaunay 地形网格，按模型比例生成真实轮廓层、雕刻编号与不重叠板材排版。
category: fabrication
tools: [toolkit_build_terrain_mesh, toolkit_slice_laser_contours]
always_on: false
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: [terrain, delaunay, contours, laser, slicing, nesting, physical model, 地形, 等高线, 三角网, 激光, 切片, 排版, 实体模型]
entryScript: null
parameters:
  type: object
  properties: {}
  additionalProperties: false
---

# Terrain and Laser Slices / 地形与激光切片

License: MIT. Bowyer–Watson triangulation is implemented locally in pure C# with no external mesh dependency.

Build a mesh only when the user explicitly requests a terrain mesh or physical model slicing workflow. Inspect source units, coordinates, elevations and tolerance, then confirm the architectural scale basis. Use `toolkit_build_terrain_mesh` with either `pointsM` (objects with x/y/z in metres) or selected point/contour `objectIds`; never both. Point sets are limited to 10,000 before triangulation. The algorithm is deterministic, deduplicates equal XY points with consistent elevation, rejects ambiguous heights and collinear point sets, preserves positive XY triangle winding and reports surface area and maximum slope.

The mesh spans the point set's convex hull and is a 2.5D height field. It does not implement breakline constraints, parcel clipping, walls, caves, overhangs or constrained triangulation. Include the intended boundary data and inspect triangles before committing to fabrication. The returned native mesh must pass geometry readback. Do not infer a closed solid from a terrain surface mesh.

For `toolkit_slice_laser_contours`, supply `meshObjectId`, `minElevationM`, `maxElevationM`, `scaleDenominator` (for example 500), `boardThicknessMm` (1–10), `sheetWidthMm`, `sheetHeightMm` and optional `gapMm`. All model elevations use metres. The exact elevation increment is `boardThicknessMm * scaleDenominator / 1000` metres: 2 mm at 1:500 gives 1 m; 3 mm gives 1.5 m. At most 1,000 candidate elevations are allowed.

Default to `commit: false`. Each physical layer is the real boundary of the terrain region above its cut plane, closed along the terrain footprint; it is not a bounding rectangle. Holes and disconnected islands remain separate loops. Coplanar interior triangle edges disappear. Output labels `L01`, `L02`, etc. correspond to reported cut elevations. Shelf packing uses physical millimetre bounds, respects gaps and creates another sheet when necessary. An oversized contour is rejected; the tool does not silently rescale or rotate it. Inspect scale, thickness, fit and contour shape before approval.

`commit: true` writes closed planar cut curves, single-stroke engraved label curves and sheet outlines in one atomic undo batch. Output world coordinates represent physical model size converted to the current document units; document units never change. User text `miki:laser:role` distinguishes `cut`, `engrave` and `sheet`. Export or select only the intended roles for machine preparation. The tool does not supply kerf compensation, laser settings or a claim that material thickness matches the nominal input.

## 中文操作要点

仅在用户明确需要地形网格或实体模型切片时创建网格。点坐标与标高以米为单位，最多 10,000 点。二维 Delaunay 构建凸包内的单值高度地形，不能表达悬挑、洞穴或强制断裂线；制作前检查边界和三角形。

切片间距为“板厚毫米 × 比例分母 ÷ 1000”米。例如 1:500 的 2 毫米板对应 1 米模型标高差。先预览真实切割轮廓、编号和板材排布，确认后再提交。轮廓过大直接报错，不擅自缩放。

提交生成按实际模型尺寸转换到文档单位的切割曲线、单线雕刻编号与板材边框，保留文档单位不变。利用 `miki:laser:role` 区分切割、雕刻与边框。板厚、切缝补偿和设备参数需另行确认；工具不会声称已经设置激光设备。
