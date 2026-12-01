---
id: "adaptive-facade"
name: "Adaptive Facade"
name_zh: "响应式百叶立面"
version: "1.0.0"
slashCommand: "/adaptive-facade"
description: "Glazed facade cells, solid mullions and solar-angle-driven louver blades with geometric WWR."
description_zh: "按太阳角度驱动玻璃分格、实体框料与百叶，并计算几何窗墙比。"
executionMode: "grasshopper"
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "parametric", "adaptive-facade"]
ghx: "adaptive-facade.ghx"
parameters:
  - name: "width_m"
    label: "Facade width"
    label_zh: "立面宽度"
    min: 12
    max: 48
    step: 0.1
    default: 24
    unit: "m"
  - name: "height_m"
    label: "Facade height"
    label_zh: "立面高度"
    min: 12
    max: 36
    step: 0.1
    default: 18
    unit: "m"
  - name: "column_count"
    label: "Panel columns"
    label_zh: "面板列数"
    min: 4
    max: 24
    step: 1
    default: 12
    unit: "count"
  - name: "row_count"
    label: "Panel rows"
    label_zh: "面板行数"
    min: 3
    max: 12
    step: 1
    default: 6
    unit: "count"
  - name: "louver_depth_m"
    label: "Louver depth"
    label_zh: "百叶深度"
    min: 0.2
    max: 0.8
    step: 0.01
    default: 0.6
    unit: "m"
  - name: "sun_elevation_deg"
    label: "Solar elevation"
    label_zh: "太阳高度角"
    min: 5
    max: 85
    step: 1
    default: 45
    unit: "deg"
  - name: "sun_azimuth_deg"
    label: "Solar azimuth from facade normal"
    label_zh: "相对立面法线的太阳方位角"
    min: -80
    max: 80
    step: 1
    default: 30
    unit: "deg"
  - name: "rotation_offset_deg"
    label: "Louver rotation adjustment"
    label_zh: "百叶转角修正"
    min: -30
    max: 30
    step: 1
    default: 0
    unit: "deg"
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

Bake only the chosen outputs through `gh_bake_outputs` and its atomic transaction. After committing, inspect the resulting objects for valid Breps, intended closure, target dimensions and layer assignment. Confirm metrics against the approved basis before reporting completion. The automated repository checks cover metadata, real binder compatibility, recipe validation, layout, deterministic GHX bytes and archive round-trip; native Rhino/Grasshopper solving and geometric readback remain the host verification step.

仅通过 `gh_bake_outputs` 的原子事务烘焙选定输出。提交后检查 Brep 有效性、预期闭合状态、目标尺寸和图层归属，依据已批准设计基础核实指标后再报告完成。仓库自动检查覆盖元数据、实际绑定器兼容性、配方验证、排版、确定性 GHX 字节及存档往返；原生 Rhino/Grasshopper 求解和几何回读属于宿主验证步骤。

## Architectural guidance / 建筑设计指导

The facade lies in the XZ plane, centred horizontally at the origin, with its bottom at Z = 0 and its outward normal toward −Y. Solar azimuth is measured from that normal; elevation is above the horizon. The louver normal tracks the solar vector projected into the YZ plane, using tilt = atan2(cos(azimuth) × cos(elevation), sin(elevation)), followed by the explicit rotation adjustment and a 0–85 degree clamp. This is a geometric control rule for a chosen sun position, not an annual energy or glare result.

立面位于 XZ 平面，水平中心在原点、底部 Z = 0，外法线朝 −Y。太阳方位角相对此法线计，高度角相对地平面计。百叶法线跟随太阳向量在 YZ 平面的投影，转角为 atan2(cos(方位角) × cos(高度角), sin(高度角))，再加显式转角修正并限制在 0–85 度。该规则服务于给定太阳位置的几何控制，不能代替全年能耗或眩光分析。

Glazing is represented by exact planar Brep faces. Mullions and transoms are closed boxes, and each panel receives one 40 mm thick solid blade set in front of the facade. The framing allowance is 60 mm on each panel edge; interior framing is therefore 120 mm wide. The glazing inset and blade thickness are fixed design constants stated here. WWR is total glazed cell area divided by the rectangular facade area, excluding the louver surfaces. Frame intersections overlap before connection detailing. Compare sun positions and manual rotation offsets while keeping facade dimensions fixed, then verify clearances and project-specific performance.

玻璃采用精确平面 Brep，竖梃与横梁采用闭合盒体，每个分格配置一块位于立面前方的 40 毫米厚实体百叶。每块玻璃边缘预留 60 毫米框料，因此内部框料宽 120 毫米；这些玻璃退边与百叶厚度为已明确的固定设计值。窗墙比为玻璃分格总面积除以矩形立面面积，不计百叶表面。框料交叉处在节点深化前保留重叠。先固定立面尺寸比较太阳位置和转角修正，再验证间隙和项目性能。

License: MIT. / 许可证：MIT。
