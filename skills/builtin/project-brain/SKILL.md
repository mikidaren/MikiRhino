---
id: project-brain
name: Project Brain
nameZh: 项目记忆
version: 1.0.0
slashCommand: /project-brain
description: Recover local project requirements and verify structured design contracts.
descriptionZh: 恢复本地项目要求并校验结构化设计契约。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["project", "constraints", "memory", "verification"]
category: core
tools: ["project_brain_initialize", "project_brain_add_documents", "project_brain_record", "project_brain_query", "project_brain_verify"]
always_on: true
entryScript: null
parameters:
  type: object
  properties: {}
  additionalProperties: false
---

# Project Brain / 项目记忆

License: MIT. Use native tools bound to the document runtime serial. Never use Python as a substitute for Project Brain; if an independently authorized script is necessary for unrelated work, it must explicitly bind `__rhino_doc__`. Use the active document's explicitly enrolled project. Do not infer project membership from filenames or neighboring files. The host recovers a bounded current project snapshot before each model request; use project_brain_query for deliberate inspection. Local versioned writes use the active approval mode. Record only user-confirmed requirements or decisions as confirmed; unconfirmed proposals remain AiAssumption. Keep source and units explicit; never enter credentials. Resolve conflicts by explicitly identifying superseded entry IDs, preserving history. Do not silently alter a user's existing confirmed requirements.

Use project_brain_verify after geometry changes against actual measurements. Supply metres for height/clearance, a ratio for coverage, and exact actual values for floor count and FAR. Explicit objectIds measure their combined vertical extent, not statutory datum height. Caller-supplied metrics must come from current native readback; missing values remain UNMEASURED. Never use an intended parameter as measured evidence. FAIL and UNMEASURED cannot certify compliance.

按已明确登记的项目恢复知识；不根据相邻文件推断项目。仅把用户实际确认的信息记为要求或决策；待核实内容为假设。版本化写入遵循当前审批模式，保留来源、单位与替代记录。几何变化后用实际读回校验全部结构化约束，缺测不等于通过，失败不等于已完成。
