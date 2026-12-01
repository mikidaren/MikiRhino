---
id: geometry-audit
name: Exact Geometry Audit
nameZh: 精确几何审查
version: 1.0.0
slashCommand: /audit
description: Inspect exact geometry validity, tolerance, naked edges, solid closure, and dimensional evidence without editing the model.
descriptionZh: 只读检查精确几何有效性、公差、裸边、实体闭合与尺寸证据，不修改模型。
executionMode: prompt
readOnly: true
rhinoVersions: ["8", "9"]
tags: ["audit", "nurbs", "brep", "tolerance"]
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

Begin with the compact document summary, request layer/block/selection summaries only when needed, and obtain exact geometry data for specified objects. Distinguish measured facts, missing observations, and proposed future repairs. Never invent numeric dimensions, areas, volumes, closure, or validity from a viewport image alone.

## Evaluate exact geometry

Inspect NURBS and analytic construction curves for validity, closure, domain, joins, and tiny segments. Inspect surfaces and Breps for valid boundaries, naked/open edges, manifoldness when available, solid closure, bounding boxes, dimensions, and volumes only when a valid solid supports them. Native Extrusion should remain native unless a user-approved operation requires conversion.

Compare the smallest relevant feature with the active absolute tolerance and state the units for every measurement. Do not silently change units or tolerance. Imported meshes may be inspected with their limitations identified, but do not create Mesh or SubD replacements unless explicitly requested.

## Report evidence and stop before repair

Group findings by object ID, severity, evidence, and suggested next action. Preserve the exact tool results and error diagnostics. A failed inspection is not evidence of valid geometry. Mark unavailable checks as unknown rather than zero or passed.

Do not modify, join, delete, remesh, or replace objects under this read-only audit. Propose a separate reviewed plan for repairs, preserving the original IDs and using in-place updates where possible. Any later write requires the normal safety gates, preview and atomic undo transaction. Design-basis and destructive-change approvals remain mandatory under automatic execution. Claim a repaired result only after that separate operation and subsequent fresh readback confirm it.
