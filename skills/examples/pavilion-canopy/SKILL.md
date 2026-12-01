---
id: pavilion-canopy
name: Pavilion Canopy
nameZh: 亭廊顶棚
version: 1.0.0
slashCommand: /pavilion-canopy
description: Adjust the span, clear height and rib count of a native Grasshopper ribbed canopy study in an already-open metre-based definition.
descriptionZh: 在已打开的米制 Grasshopper 定义中调整亭廊肋条顶棚的跨度、净高和肋条数量。
executionMode: grasshopper
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["architecture", "pavilion", "canopy", "grasshopper"]
entryScript: pavilion-canopy.ghx
parameters:
  type: object
  properties:
    span_m: {type: number, minimum: 2, maximum: 20, description: "Rib span along world X in metres; at most two decimal places."}
    height_m: {type: number, minimum: 2, maximum: 8, description: "Clear underside height in metres; at most two decimal places."}
    rib_count: {type: integer, minimum: 2, maximum: 32, description: "Number of ribs, at one-metre centre spacing along world Y."}
  required: [span_m, height_m, rib_count]
  additionalProperties: false
---

# Pavilion canopy

License: MIT. See `LICENSE`. Use this definition for a flat, open ribbed canopy
study. It contains ten native Grasshopper objects: three sliders and a connected
construction graph. No third-party component or embedded script is required.

## Before execution

Call `get_context` and confirm **document units are metres**. This stock-component
definition uses document coordinates directly. If units differ, stop and agree
on a separate metre document or an explicitly approved unit-and-scale change.
Never silently change units, tolerance, or reinterpret millimetres as metres.
Require the 0.10 m rib width, 0.25 m depth and 0.90 m clear gap to exceed document
tolerance. Confirm the world origin, +X span, +Y array direction and +Z height.

Copy this complete folder into a MikiRhino skill root, then open that installed
copy of `pavilion-canopy.ghx` on the Grasshopper canvas. The entry must already
be open; the host does not open it automatically. Call `gh_inspect_graph` and
retain the live `runtimeId`. Confirm the definition path matches the installed
entry and that `span_m`, `height_m` and `rib_count` each name exactly one slider.
An archive inspection alone has no runtime diagnostics and is not a solver test.

Approve the architectural design basis and plan, then obtain explicit approval
for the parameter batch. Submit all three arguments, for example:

```json
{"span_m":6,"height_m":3,"rib_count":7}
```

The binder rejects unknown names, missing fields, out-of-range values and
fractional rib counts. Sliders reject span/height values with more than two
decimal places. Do not clamp or round a requested value without agreement.

## Construction and expected result

`Rib corner` constructs `(span_m, 0.10, 0.25)`. `Rib solid` makes a native box
between that point and the world origin. `Elevation` creates a +Z translation
of `height_m`; `Elevated rib` applies it. `Rib positions` creates exactly
`rib_count` numbers starting at zero in steps of one. `Array vectors` turns
them into +Y translations and `Canopy ribs` moves the elevated box once per
position using Grasshopper's longest-list matching.

Each rib therefore has dimensions `span_m × 0.10 × 0.25` metres. Its underside
is at `height_m`; successive ribs have 0.90 m clear gaps. The complete bounding
box runs from `(0, 0, height_m)` to
`(span_m, rib_count - 1 + 0.10, height_m + 0.25)`. Total solid volume is
`rib_count * span_m * 0.10 * 0.25` cubic metres. The default case produces seven
ribs spanning 6 m, with an overall footprint of 6 m by 6.1 m.

Only the final output is previewed. This graph does not bake Rhino objects.
Inspect live component diagnostics after recomputing and confirm count and
dimensions on the canvas. Baking is a separate explicitly approved operation;
after a bake, use `inspect_geometry` on the created IDs to verify valid closed
Breps, dimensions and volume before claiming a CAD result. Supports, connections,
roof covering, drainage and structural sizing are separate design work.

## Definition provenance and verification

The original canopy arrangement uses native component type GUIDs and port
layouts checked against McNeel's
[dresser3 example](https://github.com/mcneel/compute.rhino3d/blob/348ec77eb20ba9712c04c9876eb8aa2fe036749e/src/hops/definitions/dresser3.gh)
and [SpikyThing example](https://github.com/mcneel/rhino-developer-samples/blob/8462fc3487f8b7a58595ef73f6a5c09f92717f60/compute/cs/SampleGHSolve/SpikyThing.gh).
The XML uses the [GH_IO archive format](https://developer.rhino3d.com/api/gh1/type/gh-io.serialization.gh-archive/).
Those external examples are references, not bundled dependencies.

Portable checks cover the actual archive, all nine wires, slider bounds and
skill binding. For a native smoke test in Rhino 8/9, open the installed copy in
a metre document, run the default batch, inspect component diagnostics, and
verify seven 6 × 0.10 × 0.25 m solids at the positions above. Repeat with
`{"span_m":4,"height_m":2.5,"rib_count":5}` and verify five ribs with a
4 × 4.1 m footprint and underside at 2.5 m. A successful XML parse alone does
not establish native solver success.
