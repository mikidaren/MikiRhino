---
id: analyze
name: Environmental Analysis and Goal Seek
nameZh: 环境分析与参数寻优
version: 1.0.0
slashCommand: /analyze
description: Measure direct sunlight, sky view, horizon openness and landmark visibility, or compare constrained Grasshopper alternatives.
descriptionZh: 测量直射日照、天空视域、水平开敞度和地标可见率，或比较满足约束的 Grasshopper 方案。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["solar", "sky", "view", "optimization"]
category: analysis
tools: ["analysis_solar_hours", "analysis_view_quality", "parametric_goal_seek", "options_present", "options_preview", "options_commit", "options_discard"]
always_on: false
entryScript: null
parameters:
  type: object
  properties:
    mode:
      type: string
      enum: ["solar", "view", "goal"]
  additionalProperties: false
---

# Environmental analysis and goal seek

License: MIT. Inspect the bound Rhino document’s units, axes and absolute tolerance. Coordinates are metres in world X east, Y north, Z up. Supply measured positions and outward nonzero normals from the intended surfaces. For another model orientation, agree on a north-aligned coordinate system before analysis. Bind any supporting script explicitly to `__rhino_doc__`. Each sample has a unique ID. Include at most 2,500 samples. Model-space meshes, surfaces, Breps, extrusions and block instances, including hidden building geometry, can obstruct rays.

For `analysis_solar_hours`, agree on latitude, east-positive longitude, calendar year (1901–2099, default 2024), date, fixed local UTC offset (including applicable daylight saving), [startHour, endHour) and required hours. Use 15, 30 or 60 minute steps and at most 24 intervals. A six-hour window permits 15-minute steps. Midpoint sampling credits each unblocked interval with its duration when the geometric solar centre is above the horizon and in front of the sample. Report point hours, mean, extrema and the share of points meeting the threshold. A sample fraction represents area only for equal-area samples.

For `analysis_view_quality`, use 16–64 sky directions and the same number of horizontal directions per point. The sky view factor is the cosine-weighted fraction of the upward hemisphere visible to a horizontal receiver. Horizontal openness counts clear horizon directions. Up to 32 landmarks use finite line-of-sight segments from the sample to each target. Report missing landmark results as unavailable. Coloured viewport patches show the sampled hours (scaled to window length) or sky view factor. Report sampling resolution with results.

For `parametric_goal_seek`, inspect the active GH document and slider IDs or unique nicknames. Supply that document's runtime ID or document GUID, or the matching installed slug of a previously bound managed parametric definition. On first use of an unmanaged definition, pair that exact target with `rhinoDocumentSerial` as decimal text from the intended Rhino document’s `get_scene_summary`. A live GH document keeps this association across Rhino document switches. Request native slider ranges, exact steps, metric names and hard bounds in their stated units. Each trial solves the actual graph and restores original controls, Rhino geometry and Grasshopper display. Use named scalar outputs such as GFA_m2, WWR_pct or SolarCompliancePct only when the graph calculates them. PreviewHeightM explicitly measures the Z span of all captured visible solution geometry and created/modified Rhino geometry in metres. A floor-area estimate defined inside a graph retains that provenance. Missing or ambiguous scalar data leaves the trial unverified.

Use a repeatable seed and 4–64 candidate evaluations. Report compliant count, achieved metrics and any remaining deficits. With presentOptions enabled, 2–4 distinct compliant candidates appear in Option Explorer. A single compliant trial or an entirely infeasible search produces a report only. Preview the selected option and obtain the normal SafetyGate approval for `options_commit`. Do not change model units or bake analysis meshes.

## 中文操作说明

确认绑定的 Rhino 文档、模型单位、公差和世界坐标朝向。以米输入采样位置与外法线，X 向东、Y 向北、Z 向上。日照分析使用明确日期、固定时区和区间中点，每点最多 24 个时段。报告日照时数、最差点、最佳点及达标点比例。天空视域因子按水平面的余弦权重计算，水平开敞度来自水平射线，地标射线到目标即截止。热图仅作视口预览。

首次使用非托管定义时，必须将其目标 ID 与目标 Rhino 文档的序列号（rhinoDocumentSerial，十进制字符串）配对。参数寻优必须绑定当前 GH 定义及可编辑滑块，读取每个候选实际求解的标量；未知指标保持未知。PreviewHeightM 是本次可见求解几何和新增或修改的 Rhino 几何的垂直总跨度。每次求解后还原原始模型与参数。至少有两个达标方案时才展示选项卡，最终提交仍需预览和批准。
