---
id: facade-louvers
name: Facade Louvers
nameZh: 立面遮阳百叶
version: 1.0.0
slashCommand: /facade-louvers
description: Create evenly spaced horizontal or vertical solid extrusion fins for one facade bay, with metre inputs converted to the bound document units.
descriptionZh: 为单个立面开间创建等距水平或竖向实体百叶，将米制参数转换为绑定文档的单位。
executionMode: python
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "facade", "shading", "exact-geometry"]
entryScript: scripts/generate_louvers.py
parameters:
  type: object
  properties:
    bayWidthM: {type: number, minimum: 0.1, maximum: 100, description: "Bay width along world X, in metres."}
    bayHeightM: {type: number, minimum: 0.1, maximum: 100, description: "Bay height along world Z, in metres."}
    louverCount: {type: integer, minimum: 1, maximum: 200, description: "Exact number of separate fins."}
    finDepthM: {type: number, minimum: 0.01, maximum: 5, description: "Projection from the facade toward world +Y, in metres."}
    layerName: {type: string, minLength: 1, maxLength: 80, description: "A top-level layer name. Nested layer separators and control characters are rejected."}
    orientation: {type: string, enum: [horizontal, vertical], description: "Optional; defaults to horizontal."}
    finThicknessM: {type: number, minimum: 0.001, maximum: 0.5, description: "Optional fin thickness in metres; defaults to 0.05."}
  required: [bayWidthM, bayHeightM, louverCount, finDepthM, layerName]
  additionalProperties: false
---

# Facade louvers

License: MIT. See `LICENSE`. Use this example for an additive, axis-aligned
shading study. `scripts/generate_louvers.py` receives `__rhino_doc__` and
`__miki_args__` from the MikiRhino runner. The runner owns the atomic transaction;
the script raises on failure so the host can roll back the batch.

## Confirm the bay

Inspect `get_context` and the intended bay. Obtain approval for the design basis
and plan, including dimensions, fin thickness, orientation and placement. The
bay begins at world `(0, 0, 0)`, spans +X, rises along +Z, and its fins project
toward +Y. Horizontal fins span the bay width and are distributed vertically;
vertical fins span its height and are distributed horizontally. Fin centres lie
at `(i + 0.5) * baySpan / louverCount`, with equal end margins.

The script requires all five required arguments; it validates optional arguments
as well. Dimensions are metres. It converts them with `RhinoMath.UnitScale`
without changing document units or tolerance. Unitless, custom or unset units
are rejected. Each dimension must exceed the absolute tolerance; fin thickness
and the clear gap between adjacent fins must also exceed it. An existing output
layer must be visible and unlocked. A top-level layer is created only after all
geometry has been constructed and validated in memory.

## Execute and inspect

Example for an approved 6 m by 3 m bay:

```json
{"bayWidthM":6,"bayHeightM":3,"louverCount":8,"finDepthM":0.45,"layerName":"Facade-Louvers","orientation":"horizontal","finThicknessM":0.05}
```

Use `orientation: "vertical"` to distribute full-height fins across the width.
The script adds closed native box extrusions, names and tags each fin, and prints
object IDs and expected dimensions in metres. It preserves existing objects;
running it again adds another set. For a revision, inspect the previous IDs and
agree a separate replacement operation instead of silently duplicating them.

After execution, call `inspect_geometry` on every created ID. Confirm the exact
count, extrusion/Brep validity, solid closure, positions, bounding dimensions
and volume. Each horizontal fin has volume `bayWidthM * finDepthM *
finThicknessM`; each vertical fin has volume `bayHeightM * finDepthM *
finThicknessM`, in cubic metres. Retain failed-operation diagnostics and do not
claim completion until fresh tool readback succeeds. Shading performance still
requires solar/daylight analysis for the site's orientation and conditions.

## RhinoCommon API references

- [UnitScale](https://developer.rhino3d.com/api/rhinocommon/type/rhino.rhinomath/)
  supplies the metre-to-document conversion.
- [CreateBoxExtrusion](https://developer.rhino3d.com/api/rhinocommon/type/rhino.geometry.extrusion/)
  constructs a capped extrusion from the exact box profile.
