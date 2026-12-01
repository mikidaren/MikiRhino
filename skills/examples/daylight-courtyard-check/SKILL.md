---
id: daylight-courtyard-check
name: Daylight and Courtyard Check
nameZh: 采光与庭院检查
version: 1.0.0
slashCommand: /daylight-courtyard
description: Review courtyard height-to-width proportions and facade glazing ratios, and distinguish those geometric checks from a measured or simulated daylight factor.
descriptionZh: 检查庭院高宽比和立面窗墙比，并将几何指标与实测或模拟的采光系数分开报告。
executionMode: prompt
readOnly: true
rhinoVersions: ["8", "9"]
tags: ["architecture", "daylight", "courtyard", "wwr"]
entryScript: null
parameters:
  type: object
  properties: {}
  additionalProperties: false
---

# Daylight and courtyard check

License: MIT. See `LICENSE`. Use this skill for an early courtyard and facade
review of existing geometry. Bind inspections to the current document serial.
Keep this workflow read only; record proposed design changes for a later task.

## Establish the measurement scope

Call `get_context`, then `openbim_inspect` with `{}`. Read its tracked element
IDs, actual geometry verification and drift warnings. If no OpenBIM project is
present, report that limitation and obtain the intended court boundary, facade
object IDs and elevations through `list_objects` and `inspect_geometry`.
Do not create an OpenBIM project merely to inspect one.

Confirm which courtyard, surrounding facades and occupied level are under
review. Obtain the document units and absolute tolerance without changing them.
Measure clear courtyard width between opposing finished faces, and height from
the stated reference level to the relevant obstruction top. Convert both to
metres once. Record object IDs, elevations, the measurement direction and the
reference level. For unequal buildings or an irregular court, report separate
sections; a bounding-box diagonal is not a clear courtyard width.

## Review geometry and glazing

Compute each section's `H/W` only when both measurements are known, positive
and larger than the document tolerance. Retain the measured H and W alongside
the ratio. Compare with a designer-supplied target if available; ask for the
target before applying a pass/fail label. H/W is a geometric enclosure proxy.

Call `sync_compute_wwr` for the confirmed facade scope. For example, after
checking the actual layer names, a layer-based call may be:

```json
{"wallLayerPattern":"Courtyard::Walls*","glazingLayerPattern":"Courtyard::Glazing*","wallAreaIncludesGlazing":true,"highlightViolations":false}
```

Use actual object IDs or existing layer filters; do not copy example names into
a real call without inspection. Supply `maxWwrThreshold` only when a target has
been agreed. Read `isComplete`, `warnings` and `evidence`. Report glazing area
divided by gross facade area, or explicitly state the opaque-wall-plus-glazing
convention when `wallAreaIncludesGlazing=false`. Distinguish unknown areas from
zero. If evidence is incomplete, label each ratio as a partial measured subset
and identify excluded IDs. Confirm outward normals and orientation conventions:
world +Y is north and +X is east unless the evidence explicitly overrides them.

## Keep daylight factor evidence separate

Neither `sync_compute_wwr` nor `openbim_inspect` calculates daylight factor.
Do not infer a daylight-factor percentage from H/W or WWR. Without a suitable
daylight simulation or simultaneous interior/exterior illuminance observations,
report **daylight factor: not evaluated**.

When suitable observations are supplied, state the sky condition, workplane,
sensor locations and unobstructed exterior horizontal reference. Exclude direct
sunlight from both readings, following the
[CIE daylight factor definition](https://cie.co.at/eilvterm/17-29-121).
For a compatible pair of illuminance values, `DF = 100 * E_inside / E_outside`
expresses the result as a percentage; reject a zero or missing
exterior value. Report a point result as a point result, not a room average.
For simulation results, retain their model assumptions, glazing transmittance,
surface reflectance, shading and sky model. Ask for the applicable assessment
standard and target before describing any regulatory outcome.

## Deliver the review

Return a compact table of section IDs, H, W, H/W, facade orientation, measured
WWR, completeness and agreed targets. Follow it with the daylight-factor status
and the evidence needed to resolve unknowns. Keep the original tool diagnostics
and distinguish measurements, supplied assumptions and design suggestions.
