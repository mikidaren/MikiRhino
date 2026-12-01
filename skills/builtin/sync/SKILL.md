---
id: cad-sync
name: Layer & Block Sync
nameZh: 图层与图块治理
version: 1.0.0
slashCommand: /sync
description: Audit layer naming and repeated blocks, propose controlled normalization, and verify GFA/WWR measurements.
descriptionZh: 审查图层命名与重复图块，提出受控整理方案，并验证建筑面积与窗墙比测量。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["cad", "layers", "blocks", "metrics"]
entryScript: null
parameters:
  type: object
  properties:
    mode:
      type: string
      enum: ["audit", "normalize", "metrics"]
      default: "audit"
    layerPattern:
      type: string
      description: Optional layer-name filter; omitted means inspect all layers.
  additionalProperties: false
---

# Layer & Block Sync

License: MIT. This skill supplies guidance; loading it never runs scripts or changes a document.

## Inspect the explicitly bound document

Read the active document serial, units, absolute tolerance, layer tree, block definitions, object counts, and selection. Bind every later operation to `__rhino_doc__` and verify the same document serial before reading or editing. Do not use implicit document state. Report missing or unreadable facts rather than inventing them.

For `mode=audit`, inspect names, hierarchy, empty layers, repeated block definitions, and inconsistent object assignments. This mode is inspection only. Identify candidate duplicates by geometry and instance transforms, not merely by matching display names. Preserve original object and definition IDs in the report.

## Propose controlled normalization

For `mode=normalize`, set an explicit design basis and project plan. Present the exact proposed layer renames, moves, merges, affected object IDs, and block substitutions. Preserve unique definitions and object attributes; update affected parts in place. Do not delete apparently unused data without inspecting references and obtaining destructive-change approval.

Preview additions in green, modifications in amber, and deletions in red. Wait for explicit approval of the design basis and any destructive change even when routine edits are automatically approved. Never infer approval from unrelated answers. Execute approved modifications in an atomic undo transaction, with rollback and cleanup on errors or cancellation.

## Measure and verify

For `mode=metrics`, state the geometric scope and measurement conventions before calculating gross floor area (GFA) or window-to-wall ratio (WWR). Obtain approval for any assumed scale or program. Use exact curves, native Extrusion, and valid closed Brep geometry where applicable; use Mesh/SubD deliverables only when requested. Existing imported meshes may be inspected, but label their measurement limitations.

Compare the smallest feature with document tolerance. Never silently convert units or change tolerance. Report GFA in explicitly named area units. Report WWR with a stated facade-area denominator and opening-area numerator; do not silently substitute glazing area for opening area.

After every modification, perform fresh inspection of object IDs, layer assignments, block references, curve closure, Brep validity, solid closure, dimensions, and relevant areas or volumes. Keep tool results and error diagnostics. Resolve each failed operation only through a later successful correction, later successful readback, and a nonblank verification summary. Claim completion only after verification succeeds.
