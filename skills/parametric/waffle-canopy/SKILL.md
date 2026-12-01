---
id: "waffle-canopy"
name: "Waffle Canopy"
name_zh: "井字肋天窗雨棚"
version: "1.0.0"
slashCommand: "/waffle-canopy"
description: "Exact quadratic canopy patches and solid orthogonal ribs around an open central skylight."
description_zh: "围绕中央开放天窗生成精确二次曲面雨棚和正交实体肋。"
executionMode: "grasshopper"
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "parametric", "waffle-canopy"]
ghx: "waffle-canopy.ghx"
parameters:
  - name: "span_x_m"
    label: "X span"
    label_zh: "X 向跨度"
    min: 12
    max: 36
    step: 0.1
    default: 24
    unit: "m"
  - name: "span_y_m"
    label: "Y span"
    label_zh: "Y 向跨度"
    min: 10
    max: 30
    step: 0.1
    default: 18
    unit: "m"
  - name: "rise_m"
    label: "Canopy rise above eaves"
    label_zh: "雨棚相对檐口矢高"
    min: 1
    max: 6
    step: 0.1
    default: 3
    unit: "m"
  - name: "rib_spacing_m"
    label: "Maximum rib spacing"
    label_zh: "最大肋间距"
    min: 0.8
    max: 3
    step: 0.1
    default: 1.5
    unit: "m"
  - name: "rib_depth_m"
    label: "Vertical rib depth"
    label_zh: "肋竖向高度"
    min: 0.25
    max: 1
    step: 0.01
    default: 0.5
    unit: "m"
  - name: "rib_width_m"
    label: "Rib width"
    label_zh: "肋宽"
    min: 0.08
    max: 0.3
    step: 0.01
    default: 0.12
    unit: "m"
  - name: "skylight_ratio"
    label: "Skylight span ratio"
    label_zh: "天窗跨度比例"
    min: 0.1
    max: 0.4
    step: 0.01
    default: 0.2
    unit: "ratio"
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

The canopy is centred on the origin with a fixed 4 m eave datum. Its exact biquadratic surface follows z = 4 + rise × (1 − (2x/span_x)²) × (1 − (2y/span_y)²). Four trimmed surface patches leave a rectangular central skylight. `skylight_ratio` is a linear span ratio in both directions; the skylight area ratio is its square. The shell is an open surface, not a thick structural solid.

雨棚以原点为中心，固定檐口标高为 4 米。精确双二次曲面为 z = 4 + 矢高 × (1 − (2x/X跨度)²) × (1 − (2y/Y跨度)²)。四个裁剪曲面片保留矩形中央天窗。`skylight_ratio` 为两个方向的线性跨度比例，开口面积比例为其平方。外壳为开放曲面，尚非有厚度的结构实体。

Each rib has an exact quadratic top curve and a vertically offset bottom curve, closed and extruded to a solid Brep. Orthogonal ribs stop at the skylight boundary. Rib spacing is distributed evenly and never exceeds the specified maximum. Intersections overlap before connection detailing; gross rib volume counts that overlap and is not net fabricated volume. Roof shell and rib top coincide along rib centrelines; each rib has constant extrusion width. Use engineering analysis to choose rise, depth and spacing, then detail intersections, edge support, drainage and skylight glazing.

每根肋由精确二次顶曲线及竖向偏移底曲线闭合后拉伸为实体 Brep，正交肋在天窗边界处终止。肋均匀分布，间距不超过所设上限。节点深化前交叉肋相互重叠，毛体积包含重叠，不能作为净加工体积。肋中心线处的顶面与屋面一致，每根肋采用恒定挤出宽度。通过结构分析确定矢高、肋高和间距，并深化交接节点、边缘支承、排水及天窗玻璃。

License: MIT. / 许可证：MIT。
