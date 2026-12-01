---
id: cad-sync
name: Layer & Block Sync
nameZh: 图层与图块治理
version: 1.1.0
slashCommand: /sync
description: Audit layer naming and repeated blocks, propose controlled normalization, and verify GFA/WWR measurements.
descriptionZh: 审查图层命名与重复图块，提出受控整理方案，并验证建筑面积与窗墙比测量。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["cad", "layers", "blocks", "metrics"]
category: architecture
tools: ["sync_audit_scene", "sync_plan_cleanup", "sync_apply_cleanup", "sync_compute_gfa", "sync_compute_wwr"]
always_on: false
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
    rulePreset:
      type: string
      enum: ["clean", "aia", "iso13567"]
      default: "clean"
  additionalProperties: false
---

# Layer & Block Sync

License: MIT. This skill supplies guidance; loading it never runs scripts or changes a document.

## Inspect the explicitly bound document

Begin with `get_scene_summary`, then call `sync_audit_scene`. The native tools bind the active Rhino document by runtime serial and recheck that binding on Rhino's UI thread. Read the units and absolute tolerance before interpreting any measurement. Any optional script must use the explicitly supplied `__rhino_doc__`. Report missing or unreadable facts rather than inventing them.

For `mode=audit`, report the `sync_audit_scene` findings with their exact object, layer, and definition IDs. It includes hidden/locked objects and block definition members when deciding whether a layer is empty. A valid open surface can have naked edges: report the boundary evidence without calling every open surface an invalid solid. Micro-object diagnostics compare the bounding diagonal with document tolerance; a large planar face is not tiny merely because its bounding volume is zero. Duplicate candidates compare definition-local geometry, nested reference transforms, member attributes, and metadata. Matching names alone do not establish duplicates.

## Propose controlled normalization

For `mode=normalize`, set the design basis and project plan required by the session, then call `sync_plan_cleanup` with the requested `rulePreset`. The result is a dry-run plan with `layerRenames`, `layerDeletes`, `objectRenames`, `blockConsolidations`, `sceneHash`, and `planHash`. Present those exact operations and the native amber preview. The planner preserves Default, current, parent, and reference layers; it does not repair or delete invalid or tiny geometry. It reserves existing names to prevent collisions and rename cycles.

`clean` produces normalized names. `aia` produces discipline/major-group names, using existing wall/floor/door/glazing hints and `GENR` when the category is unknown. `iso13567` supplies an `A-<element>-M` naming convention. These are conservative naming presets, not certification of a firm's complete AIA or ISO 13567 classification; obtain a firm mapping before making that claim.

After explicit approval, call `sync_apply_cleanup` with only the exact issued `planHash`. Do not construct or substitute operations. This tool is marked destructive, so YOLO cannot bypass approval. It re-snapshots the scene, verifies the plan and native geometry equivalence, then performs one synchronous atomic undo transaction. Direct block instances retain their IDs, attributes, and transforms; nested definitions retain their member attributes and transforms. Redundant definitions are removed only after all retained references pass readback. A stale preview, altered hash, missing object, failed write, failed preview, or cancellation aborts the pending batch. Start a fresh run after external edits invalidate the host; do not reset the guard or reuse an earlier approval.

## Measure and verify

For `mode=metrics`, state the scope and measurement convention. `sync_compute_gfa` accepts optional `objectIds` or `layerPattern` (`*` and `?` wildcards), `levelBandHeightM`, and `originElevationM`. Without an explicit scope, floor/slab role hints select objects. Native measurements use horizontal trimmed floor faces or the upper closed extrusion profile minus inner holes. Closed slabs contribute their upper footprint once, never the sum of sides, bottom, and top. A closed Brep with upward horizontal faces at different elevations is excluded as unsupported, making the report incomplete; use separate floor objects to measure its levels. A normal slab's downward bottom does not cause this exclusion. Level bands are anchored at `originElevationM`; negative levels represent basements. State the requested band height and upper-surface elevation convention.

`sync_compute_wwr` accepts the same scope filters plus `wallLayerPattern`, `glazingLayerPattern`, `maxWwrThreshold`, `wallAreaIncludesGlazing`, and `highlightViolations`. Role classification uses object/geometry user text (`miki:role` or `role`), layer tokens, then material hints; evidence retains the source and original layer/material names. Values `wall`, `glazing`/`glass`/`window`, and `floor`/`slab` are supported. Explicit role filters override inferred roles, and overlapping wall/glazing filters produce warnings. Unclassified explicitly requested objects remain incomplete observations.

WWR defaults to glazing area divided by gross facade area. Wall outer loops include all openings, including door holes; glazing uses its actual trimmed area. For explicitly chosen `wallAreaIncludesGlazing=false`, the denominator is measured opaque wall area plus glazing, and this convention must be reported. A measured zero opaque wall plus glazing can be 100% curtain wall; absent wall evidence remains unknown. World +Y is N and +X is E. Normals are binned into N/E/S/W/Roof, with N/S winning horizontal diagonal ties and slopes of at least 45 degrees entering Roof. `miki:orientation` or `orientation` can explicitly supply N/E/S/W/Roof. Verify outward normals; closed solids without an explicit facade orientation are excluded with warnings. `highlightViolations=true` uses the existing red display overlay for the exact violating wall and glazing IDs; it does not delete them.

Compare features with document tolerance. Native samples use `areaDocumentUnitsSquared`; the pure engine converts them once to square metres. `areaM2`, when supplied, is already square metres and is never converted again. Never silently change document units or tolerance. Read `isComplete`, `warnings`, and `evidence` before quoting a result. When `isComplete=false`, identify the excluded IDs and label any numeric total or ratio as a partial measured subset. Null values are unknown, not zero. The WWR tool measures glazing, so do not describe its numerator as all openings or as a regulatory compliance result without a separately agreed convention.

After `sync_apply_cleanup`, review its returned audit, then call `sync_audit_scene` and `list_objects` for a fresh inspection of names, layers, and block references. Use `inspect_geometry` for relevant changed IDs to confirm geometry validity, closure, dimensions, and available area/volume. Rerun `sync_compute_gfa` or `sync_compute_wwr` when metrics are acceptance criteria. Keep tool results and diagnostics. Resolve a failed operation only through a subsequent correction, subsequent fresh readback, and a nonblank verification summary. Claim completion only after that verification succeeds.
