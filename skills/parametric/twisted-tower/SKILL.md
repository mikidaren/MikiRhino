---
id: "twisted-tower"
name: "Twisted Tower"
name_zh: "扭转与收分塔楼"
version: "1.1.0"
slashCommand: "/twisted-tower"
description: "Anchored twisted tower prototype with elliptical or rectangular footprints, detailed facade and geometric contracts."
description_zh: "带锚点的椭圆或矩形扭转塔楼原型，提供幕墙细节、阳台及可验证几何契约。"
executionMode: "grasshopper"
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "parametric", "twisted-tower", "monroe", "absolute-world", "skyscraper", "elliptical", "梦露大厦", "扭转塔楼", "高层塔楼", "椭圆塔楼"]
ghx: "twisted-tower.ghx"
parameters:
  - name: "width_m"
    label: "Base width"
    label_zh: "底部宽度"
    min: 12
    max: 60
    step: 0.1
    default: 30
    unit: "m"
  - name: "depth_m"
    label: "Base depth"
    label_zh: "底部进深"
    min: 12
    max: 60
    step: 0.1
    default: 24
    unit: "m"
  - name: "floor_count"
    label: "Occupied floors"
    label_zh: "使用楼层数"
    min: 6
    max: 60
    step: 1
    default: 24
    unit: "count"
  - name: "floor_height_m"
    label: "Floor-to-floor height"
    label_zh: "层高"
    min: 2.5
    max: 5
    step: 0.1
    default: 3.6
    unit: "m"
  - name: "twist_deg"
    label: "Total roof rotation"
    label_zh: "屋顶总转角"
    min: -180
    max: 180
    step: 1
    default: 60
    unit: "deg"
  - name: "top_scale"
    label: "Roof footprint scale"
    label_zh: "屋顶平面缩放比"
    min: 0.3
    max: 1.2
    step: 0.01
    default: 0.65
    unit: "ratio"
  - name: "slab_thickness_m"
    label: "Slab thickness"
    label_zh: "楼板厚度"
    min: 0.15
    max: 0.6
    step: 0.01
    default: 0.25
    unit: "m"
  - name: "model_units_per_m"
    label: "Model units per metre"
    label_zh: "每米模型单位数"
    min: 1e-06
    max: 1000
    step: 1e-06
    default: 1
    unit: "model units/m"
  - name: "tolerance_m"
    label: "Construction tolerance"
    label_zh: "构造公差"
    min: 1e-06
    max: 0.01
    step: 1e-06
    default: 0.001
    unit: "m"
  - name: "anchor_x_m"
    label: "Anchor east X"
    label_zh: "锚点 X"
    min: -5000
    max: 5000
    step: 0.01
    default: 0
    unit: "m"
  - name: "anchor_y_m"
    label: "Anchor north Y"
    label_zh: "锚点 Y"
    min: -5000
    max: 5000
    step: 0.01
    default: 0
    unit: "m"
  - name: "base_azimuth_deg"
    label: "Base azimuth"
    label_zh: "基底朝向"
    min: -180
    max: 180
    step: 0.1
    default: 0
    unit: "deg"
  - name: "balcony_overhang_m"
    label: "Balcony overhang"
    label_zh: "阳台外挑"
    min: 0
    max: 4
    step: 0.1
    default: 0
    unit: "m"
  - name: "mullion_count"
    label: "Perimeter mullions"
    label_zh: "幕墙竖梃"
    min: 0
    max: 48
    step: 1
    default: 0
    unit: "count"
parameterOptions:
  footprint_shape: {type: string, enum: ["rectangle", "ellipse"]}
  twist_profile: {type: string, enum: ["linear", "sinusoidal", "segmented"]}
  include_balustrades: {type: boolean}
  include_core_podium_crown: {type: boolean}
---

# Anchored twisted tower / 锚点扭转塔楼

License: MIT. The packaged recipe is an editable Grasshopper prototype, not an as-built survey of the Absolute World towers. Keep the original nine numeric controls and their defaults. Record the exact design basis and update the project plan; in YOLO proceed after the safety gate without verbal confirmation. In manual mode wait for the required approval.

九个基础滑块保持原定义。通过 set_design_basis 和 update_project_plan 记录设计依据及计划；YOLO 自动模式通过安全门后继续，手动模式等待确认。该原型是参数化建筑模型，不是梦露大厦实测复刻。

## Inputs and local placement / 参数与定位

All lengths are in metres. Set model_units_per_m to the actual bound document unit conversion (1 for metres, 1000 for millimetres). Scripts explicitly check __rhino_doc__ when available and never change document units or tolerance. Use the OSM origin's local east/north coordinates to set anchor_x_m and anchor_y_m; base_azimuth_deg is the counterclockwise rotation from +X. Do not guess global coordinates. A portable GHX has no document binding until loaded; all geometry depends on graph inputs. The smallest feature must exceed ten effective tolerances.

For a detailed Absolute World-inspired starting configuration, try footprint_shape=ellipse, twist_profile=segmented, width_m=38, depth_m=27, floor_count=50, floor_height_m=3.4, twist_deg=150, top_scale=0.9, balcony_overhang_m=2.8, mullion_count=42, include_balustrades=true, include_core_podium_crown=true. These are adjustable prototype dimensions, not sourced dimensions of the real building. The four equal-height segments distribute total rotation as 10%, 42%, 36%, and 12%. The original rectangle and linear defaults remain. Balcony overhang expands each floor slab; floor count excludes the roof profile. Glass facade is intentionally an open loft surface; other modeled solid parts must be valid and closed. The podium is a two-storey enclosing ring and the inset crown terminates at the roof height.

## Native workflow and contracts / 原生闭环与契约

1. Activate the packaged /twisted-tower skill and call skill_twisted_tower directly with bounded controls. It creates a live managed GH definition with four declared geometry contracts and eight semantic bake targets; do not hand-build dozens of nodes when the packaged prototype fits. 激活后直接调用 skill_twisted_tower 生成带四项契约和八个语义烘焙目标的活体 GH 定义。 The built-in skill can construct a fresh live graph directly from its hash-pinned package when the associated GHX is not open; when open, the existing binder updates it. A subsequent gh_set_parameters call can adjust the managed graph. No run_python_script geometry fallback. Verify GH solution diagnostics.
2. Call gh_bake_outputs with the returned ghDocumentId to bake all available semantic outputs and validate the contracts; only specify nodeTargets for a deliberately partial bake. 直接使用返回的 ghDocumentId 调用 gh_bake_outputs 进行全量契约校验和语义图层烘焙。 Layers: Tower::Glass, Tower::Mullions, Tower::Balcony, Tower::Balustrade, Tower::Handrail, Tower::Core, Tower::Podium, Tower::Crown. Optional outputs are absent when disabled, not fabricated. Inspect the contractChecks receipts for occupied-floor count, valid closed solids, observed roof height, and (when enabled) core clearance. A FAIL requires adjusting the relevant controls and solving again. Verify fresh inspect_geometry readback after successful baking.
3. Use site_fetch_osm(createRoadSurfaces: true) with the known location and local datum; assign native render_assign_pbr_material presets to semantic layers (curtain-glass, white-concrete, dark-metal, balustrade-glass, context-mass, asphalt, park, water).
4. Use render_apply_viewport_style with exact document-unit camera location/target, lensMm and saveNamedView. Use render_capture_views with those named views and a safe project-relative output directory. Do not use run_python_script for materials, roads, camera or facade details.

## Metrics and limits / 指标与边界

The original GFA panel sums occupied enclosed footprint area (ellipse factor pi/4 when selected) and excludes the roof and exterior balcony overhang. It does not subtract cores or local code exclusions. The contract clearance is a conservative bound based on measured geometry, not a design assumption. The package is a concept prototype; check actual native Rhino/Grasshopper solving, validity, proportions and rendering before claiming deliverability.
