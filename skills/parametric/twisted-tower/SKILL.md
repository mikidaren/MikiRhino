---
id: "twisted-tower"
name: "Twisted Tower"
name_zh: "扭转与收分塔楼"
version: "1.0.0"
slashCommand: "/twisted-tower"
description: "Twisted and tapered tower profiles, lofted envelope, solid floor slabs and live gross floor area."
description_zh: "生成扭转收分塔楼轮廓、放样外壳、实体楼板和实时总建筑面积。"
executionMode: "grasshopper"
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "parametric", "twisted-tower"]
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
---

## Use and approval / 使用与确认

Read the active document context and agree the design basis, scale, origin and orientation before generating or baking geometry. Record the exact basis through `set_design_basis` and obtain its explicit approval; then use `update_project_plan`. Choose slider variants for A/B/C options without treating template defaults as an approved brief. Inspect the recipe and graph diagnostics before requesting a solve. Recompute executes Python and uses the normal approval gate.

先读取活动文档上下文，明确设计依据、尺度、原点与朝向。通过 `set_design_basis` 记录并明确批准具体依据，再设置 `update_project_plan`。模板默认值仅用于起步，不能代替已批准的任务书。A/B/C 方案使用明确的参数组合；计算前检查配方和图诊断，Python 重算遵循正常审批流程。

All dimensional sliders are in metres. Set `model_units_per_m` explicitly: 1 for metre documents, 1000 for millimetre documents, or the verified conversion for another unit system. The template never changes document units or tolerance. In a live build, `__rhino_doc__` is the captured document and the script checks the conversion against it. In the portable GHX, `__rhino_doc__` is `None`; geometry depends only on graph inputs. `tolerance_m` is explicit and cannot reduce a bound document's existing tolerance. The smallest modeled feature must exceed ten effective tolerances.

所有长度参数均以米计。`model_units_per_m` 必须显式设置：米制文档为 1，毫米制文档为 1000，其他单位使用已核实的换算值。模板不修改文档单位或公差。活动构建的 `__rhino_doc__` 为已捕获文档，并用于检查单位换算；可移植 GHX 中该值为 `None`，几何只依赖图输入。显式 `tolerance_m` 不会降低绑定文档的既有公差，最小构造尺寸须大于十倍有效公差。

## Graph and delivery / 图与交付

The five groups run from `01_inputs` to `05_output`. Named sliders are packed as JSON strings through the stock Python component's fixed item inputs `x` and `y`; no custom component ports or implicit document lookups are needed. The final geometry parameters are the bake targets. Load the matching GHX explicitly before invoking the skill's parameter binder; an invocation patches the already-open associated definition and does not silently open another file.

五个分组依次为 `01_inputs` 至 `05_output`。命名滑块通过标准 Python 组件固定的逐项输入 `x`、`y` 汇入 JSON 字符串，不依赖自定义端口或隐式文档。最终几何参数为烘焙目标。调用技能参数绑定前须明确打开对应 GHX；调用只修改已经打开且关联的定义，不会静默打开其他文件。

Bake only the chosen outputs through `gh_bake_outputs` and its atomic transaction. For a complete native presentation workflow, use /twisted-tower or gh_build_graph, gh_bake_outputs, site_fetch_osm with createRoadSurfaces: true, render_assign_pbr_material, render_apply_viewport_style with saveNamedView, and render_capture_views. Activate the relevant site and render packs if needed. Use native tools for these steps; do not substitute run_python_script for materials, roads, camera or baking. The existing template remains a massing model, not a verified detailed Absolute World replica. After committing, inspect the resulting objects for valid Breps, intended closure, target dimensions and layer assignment. Confirm metrics against the approved basis before reporting completion. The automated repository checks cover metadata, real binder compatibility, recipe validation, layout, deterministic GHX bytes and archive round-trip; native Rhino/Grasshopper solving and geometric readback remain the host verification step.

仅通过 `gh_bake_outputs` 的原子事务烘焙选定输出。提交后检查 Brep 有效性、预期闭合状态、目标尺寸和图层归属，依据已批准设计基础核实指标后再报告完成。仓库自动检查覆盖元数据、实际绑定器兼容性、配方验证、排版、确定性 GHX 字节及存档往返；原生 Rhino/Grasshopper 求解和几何回读属于宿主验证步骤。

## Architectural guidance / 建筑设计指导

The origin is the centre of the ground footprint; +Z is up. Each level is a centred rectangle rotated by a linearly increasing angle and scaled linearly toward `top_scale` at the roof. The tower contains `floor_count` occupied floor slabs at levels 0 through n−1 and one additional roof profile at n × `floor_height_m`. The native Loft component produces the continuous open envelope; slabs are capped solid extrusions. Envelope closure is intentionally different from slab closure.

原点位于首层平面中心，+Z 向上。各层矩形围绕中心逐层旋转，并线性缩放至屋顶 `top_scale`。共有 `floor_count` 块使用楼层楼板，标高为 0 至 n−1 层；另有 n × `floor_height_m` 处的屋顶轮廓。原生 Loft 组件生成连续开放外壳，楼板为封口实体拉伸。

Live GFA sums the actual rectangular occupied-floor footprints and excludes the roof profile. The area panel measures every level curve through the native Area component, so its last value is the roof footprint. GFA is gross geometric floor area before cores, voids or jurisdiction-specific exclusions. Compare moderate twist and taper changes first; inspect corner movement, facade span and floor-to-floor clearances before adopting stronger rotation. Slabs do not include a core, columns or service openings.

实时总建筑面积为使用楼层矩形轮廓面积之和，不计屋顶轮廓。面积面板通过原生 Area 组件测量全部楼层曲线，最后一项为屋顶面积。该指标尚未扣除核心筒、洞口或当地规范规定的面积。先比较适中的扭转与收分，再检查角点位移、幕墙跨度和层间净距。楼板尚不包含核心筒、柱和设备洞口。

License: MIT. / 许可证：MIT。
