---
id: geometry-audit
name: Exact Geometry Audit
nameZh: 精确几何审查
version: 1.1.0
slashCommand: /audit
description: Inspect exact geometry validity, tolerance, naked edges, solid closure, and dimensional evidence without editing the model.
descriptionZh: 只读检查精确几何有效性、公差、裸边、实体闭合与尺寸证据，不修改模型。
executionMode: prompt
readOnly: true
rhinoVersions: ["8", "9"]
tags: ["audit", "nurbs", "brep", "tolerance"]
category: core
tools: ["sync_audit_scene", "sync_compute_gfa", "sync_compute_wwr"]
always_on: true
entryScript: null
parameters:
  type: object
  properties:
    objectIds:
      type: array
      items:
        type: string
    checks:
      type: array
      items:
        type: string
        enum: ["validity", "closure", "tolerance", "dimensions", "volume"]
  additionalProperties: false
---

# Exact Geometry Audit

License: MIT. This skill is read-only guidance. Parsing, loading, or projecting it never executes scripts or repairs geometry.

## Bind and scope the inspection

Read document identity, runtime serial, units, tolerance, active viewport, and selection. Bind tools and any future inspection script explicitly to `__rhino_doc__`, and verify the serial again before accessing geometry. When `objectIds` is supplied, inspect only those targets and report missing IDs. Otherwise ask whether to inspect the selection or the entire document when the scope is ambiguous.

Begin with `get_scene_summary`. For a whole-document audit, call the read-only `sync_audit_scene` tool to obtain empty layers, invalid geometry/naked edges, unnamed or tiny objects, naming violations, and duplicate block candidates. For explicit `objectIds`, use `inspect_geometry` for each target and report missing IDs; do not widen that requested scope silently. Use `list_layers` and `list_objects` for targeted attribution. Distinguish measured facts, missing observations, and proposed future repairs. Never invent numeric dimensions, areas, volumes, closure, or validity from a viewport image alone.

## Evaluate exact geometry

Inspect NURBS and analytic construction curves for validity, closure, domain, joins, and tiny segments. Inspect surfaces and Breps for valid boundaries, naked/open edges, manifoldness when available, solid closure, bounding boxes, dimensions, and volumes only when a valid solid supports them. Native Extrusion should remain native unless a user-approved operation requires conversion.

Compare the smallest relevant feature with the active absolute tolerance and state the units for every measurement. Do not silently change units or tolerance. Imported meshes may be inspected with their limitations identified, but do not create Mesh or SubD replacements unless explicitly requested.

Interpret `sync_audit_scene` carefully: a valid open surface can have naked edges, a large planar object has zero bounding volume without being micro-geometry, and duplicate definitions require geometry/attribute equivalence rather than similar names. Definition members and hidden objects participate in empty-layer checks. Retain exact diagnostic IDs.

When area or facade ratios are requested, use `sync_compute_gfa` and `sync_compute_wwr`. Both are read-only. GFA uses horizontal upper floor footprints with holes removed, in square metres, grouped by explicit metre elevation bands. WWR defaults to trimmed glazing divided by wall gross outer-boundary area including all openings; report the optional opaque-wall-plus-glazing convention if selected. Roles come from user text, layer, or material hints; explicit facade orientation is required for ambiguous solids. `highlightViolations=true` displays the exact violating wall/glazing IDs in red without modifying them. Read `isComplete`, `warnings`, and `evidence`: a partial subset is not a complete model total, and null means unknown. Do not infer opening area or regulatory compliance from glazing measurements.

## Report evidence and stop before repair

Group findings by object ID, severity, evidence, and suggested next action. Preserve the exact tool results and error diagnostics. A failed inspection is not evidence of valid geometry. Mark unavailable checks as unknown rather than zero or passed.

Do not modify, join, delete, remesh, or replace objects under this read-only audit. A separate `/sync` normalization may use `sync_plan_cleanup` to preview exact changes and, after explicit destructive approval, `sync_apply_cleanup` with the issued `planHash`. Never invoke apply as part of this audit. The native apply tool verifies the current scene, preserves instance attributes/transforms and protected layers, and uses one atomic undo transaction. Design-basis and destructive-change approvals remain mandatory under automatic execution. Claim a repaired result only after that separate operation, `sync_audit_scene`, and targeted `inspect_geometry`/`list_objects` readback confirm it.
