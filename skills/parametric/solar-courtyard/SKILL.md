---
id: "solar-courtyard"
name: "Solar Courtyard"
name_zh: "阶梯式日照庭院"
version: "1.0.0"
slashCommand: "/solar-courtyard"
description: "Stepped courtyard masses with a south view corridor, terrace outlines and massing area estimates."
description_zh: "生成保留南向视廊的阶梯式庭院体量、露台轮廓和体量面积估算。"
executionMode: "grasshopper"
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "parametric", "solar-courtyard"]
ghx: "solar-courtyard.ghx"
parameters:
  - name: "width_m"
    label: "Site width"
    label_zh: "场地宽度"
    min: 48
    max: 100
    step: 1
    default: 60
    unit: "m"
  - name: "depth_m"
    label: "Site depth"
    label_zh: "场地进深"
    min: 40
    max: 100
    step: 1
    default: 48
    unit: "m"
  - name: "court_width_m"
    label: "Courtyard width"
    label_zh: "庭院宽度"
    min: 16
    max: 30
    step: 1
    default: 20
    unit: "m"
  - name: "court_depth_m"
    label: "Courtyard depth"
    label_zh: "庭院进深"
    min: 10
    max: 24
    step: 1
    default: 16
    unit: "m"
  - name: "south_height_m"
    label: "South minimum height"
    label_zh: "南侧最低高度"
    min: 6
    max: 15
    step: 1
    default: 9
    unit: "m"
  - name: "north_height_m"
    label: "North maximum height"
    label_zh: "北侧最高高度"
    min: 18
    max: 60
    step: 1
    default: 30
    unit: "m"
  - name: "terrace_steps"
    label: "Terrace height bands"
    label_zh: "露台高度分带数"
    min: 3
    max: 10
    step: 1
    default: 6
    unit: "count"
  - name: "view_corridor_m"
    label: "South view corridor"
    label_zh: "南向视廊宽度"
    min: 4
    max: 12
    step: 0.1
    default: 10
    unit: "m"
  - name: "floor_height_m"
    label: "Estimated floor-to-floor height"
    label_zh: "估算层高"
    min: 2.5
    max: 4.5
    step: 0.1
    default: 3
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

Bake only the chosen outputs through `gh_bake_outputs` and its atomic transaction. After committing, inspect the resulting objects for valid Breps, intended closure, target dimensions and layer assignment. Confirm metrics against the approved basis before reporting completion. The automated repository checks cover metadata, real binder compatibility, recipe validation, layout, deterministic GHX bytes and archive round-trip; native Rhino/Grasshopper solving and geometric readback remain the host verification step.

仅通过 `gh_bake_outputs` 的原子事务烘焙选定输出。提交后检查 Brep 有效性、预期闭合状态、目标尺寸和图层归属，依据已批准设计基础核实指标后再报告完成。仓库自动检查覆盖元数据、实际绑定器兼容性、配方验证、排版、确定性 GHX 字节及存档往返；原生 Rhino/Grasshopper 求解和几何回读属于宿主验证步骤。

## Architectural guidance / 建筑设计指导

The site is centred at the origin, with north at +Y and up at +Z. A rectangular court remains open to the sky, and a continuous central south corridor connects it to the site edge. The lower south and taller north bands are a geometric starting point for sunlight and view studies. Every strip is a separate closed box Brep; adjoining strips share faces and are not Boolean-unioned. Roof outlines identify terraces and setbacks.

场地以原点为中心，+Y 为北、+Z 向上。矩形庭院保持露天，并通过连续南向中央视廊连接场地边缘。南低北高的分带提供日照与视线研究的几何起点。每段均为独立闭合盒状 Brep，相邻体量共面，尚未布尔合并；屋顶轮廓用于识别露台与退台。

The GFA estimate counts complete `floor_height_m` intervals in each mass and sums footprint × floor count. It excludes neither circulation nor service space and is explicitly a massing estimate. FAR divides that estimate by the rectangular site area. Keep the corridor width and courtyard dimensions fixed while comparing height distributions, then test solar access using the project's location, dates and neighbouring geometry. This template does not run a solar simulation or certify planning compliance.

总建筑面积估算按各体量中完整的 `floor_height_m` 层数计算，再累加平面面积 × 层数；尚未扣除交通或设备空间。容积率为该估算值除以矩形场地面积。比较高度分布时先固定视廊和庭院尺度，再结合项目地点、日期和周边体量检验日照。模板不运行日照模拟或判定规划合规性。

License: MIT. / 许可证：MIT。
