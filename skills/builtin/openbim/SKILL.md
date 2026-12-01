---
id: openbim
name: OpenBIM Spatial Reviewer
nameZh: OpenBIM 空间审查
version: 1.0.0
slashCommand: /openbim
description: Build a multi-storey project, inspect exact solids, and review room programs and circulation.
descriptionZh: 创建多楼层项目，检查精确实体，并审查房间指标和交通可达性。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "openbim", "circulation"]
category: architecture
tools: ["openbim_catalog", "openbim_apply", "openbim_inspect", "openbim_review_spatial", "openbim_export_ifc"]
always_on: false
entryScript: null
parameters:
  type: object
  properties: {}
  additionalProperties: false
---

# OpenBIM spatial review

License: MIT. Bind every operation to the current document serial. Any supplementary Rhino script must use `__rhino_doc__`. Confirm the design basis, including floor elevations, program, and project scale, before submitting geometry.

Inspect `openbim_catalog` for the project schema. Coordinates, opening offsets, thicknesses and elevations are in metres. Supply each unclosed polygon ring in boundary order. Give every element a stable unique id. Reuse componentTypes through instances with a position, level, and optional rotation in degrees. A door offset measures from the start of its host wall to the near jamb. A stair's two landingSpaceIds follow its from and to levels.

Submit a full project at revision zero for initial creation. For later changes use `openbim_apply` with a patch containing expectedRevision and collection deltas with upsert arrays of records or remove arrays of ids. Inspect before retrying a rejected revision. Preserve unrelated objects and the active document units.

Call `openbim_inspect` after every edit. If tracked geometry has drifted, stop and reconcile the changes with the designer. Use `openbim_review_spatial` to review actual synchronized state and request highlight to show failing elements in red. Report measured area violations and unreachable space ids. Conceptual checks do not provide statutory building-code, fire-egress or structural certification.
