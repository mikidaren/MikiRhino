---
id: drawing-pack
name: Drawing Preparation
nameZh: 图纸准备
version: 2.0.0
slashCommand: /drawing
description: Create section cuts, generate styled Make2D curves, compose scaled layouts, and export verified vector PDFs with native drawing tools.
descriptionZh: 使用原生图纸工具创建剖切、生成带样式的二维线图、组合比例布局并导出已核验的矢量 PDF。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["drawing", "sections", "layout", "pdf"]
category: documentation
tools: ["drawing_create_section_cut", "drawing_create_section", "drawing_generate_make2d", "drawing_compose_layout", "drawing_create_layout", "drawing_add_dimensions", "drawing_export_pdf"]
always_on: false
entryScript: null
parameters:
  type: object
  properties:
    stage:
      type: string
      enum: ["plan", "sections", "make2d", "layout", "export"]
      default: "plan"
    sheet:
      type: object
      properties:
        name:
          type: string
        scale:
          type: number
          exclusiveMinimum: 0
      additionalProperties: false
  additionalProperties: false
---

# Drawing Preparation

License: MIT. This prompt skill orchestrates the in-process drawing tools. Loading the skill does not modify the document or write a file.

## Establish the drawing basis

Inspect the explicitly bound document with `get_scene_summary`, `list_layers`, `list_objects`, and `inspect_geometry`. Retain its runtime serial, model units, absolute tolerance, source object IDs, required views, paper size, and output destination. Ask for missing drawing choices. Use an explicitly named parallel view supplied by the user, or the clipping-plane ID returned by stage 1; an orbitable active viewport is not a stable drawing basis.

If an additional reviewed Python inspection is needed, bind it to the injected `__rhino_doc__` and verify the document serial. Never use `scriptcontext.doc` or implicit `rhinoscriptsyntax` document state.

Record the design basis and project plan. Obtain explicit approval of dimensional and scale assumptions; an unrelated answer or automatic execution mode cannot approve them. Prefer an explicit scale denominator of 20, 50, 100, 200, or 500. If the user requests automatic fitting, explain and obtain approval for the largest-fitting-standard-scale rule, then report the exact returned denominator. Preserve document units and tolerance throughout.

## 1. Create the section cut

Call `drawing_create_section_cut` with a unique `name`, `plane`, `direction`, `widthM`, and `heightM`. For a plan (`plane: "xy"`), supply `elevationM`; for a vertical section (`"xz"` or `"yz"`), supply `offsetM`. Every position and clipping-plane display extent is in metres, even when the model uses millimetres, centimetres, feet, or another physical unit. Positive normals are +Z for xy, +Y for xz, and +X for yz; `direction: "negative"` reverses the normal. The clipping plane is infinite; its display rectangle does not crop the resulting drawing.

For a filled cut, set `includePoche: true`, provide the solid source `objectIds` and select `Solid`, `ANSI31`, or `DiagonalCross`. Set the approved `scaleDenominator` for a line pattern to give it 3.175 mm spacing on paper. Inspect the returned hatches and verify any shaft or courtyard holes.

Retain `clippingPlaneId`, the returned origin and normal, and the source object IDs. Confirm the plane is on the intended side of the model before continuing. Existing geometry and existing section objects are preserved.

## 2. Generate the 2D drawing

Call `drawing_generate_make2d` with a unique `viewName`, explicit `objectIds`, and `namedView`, `clippingPlaneId`, or both. With both, the named view supplies the projection and the clipping plane supplies the cut. Use `includeHidden: false` only when hidden lines are intentionally omitted. Native hidden-line computation keeps section-cut semantics and places new planar curves on `Drawing::<ViewName>::Cut|Visible|Hidden|Silhouette` layers. Cut, visible, and hidden print widths are 0.70, 0.35, and 0.18 mm; silhouettes use 0.50 mm. Centerline and Annotation layers are also prepared. Source objects, including supported nested block geometry, are retained.

Retain returned curve IDs and role counts. Inspect representative curves and expected section boundaries with `inspect_geometry`; distinguish an open section from an expected closed boundary. A zero cut count is evidence that must be checked against the intended plane. Output names are never silently reused or overwritten.

For dimensions, call `drawing_add_dimensions` on the generated `viewName` before composing the sheet. Supply an edge, ordered `coordinatesM` relative to the view’s lower-left corner, and the approved `scaleDenominator`. Specify optional `levelsM`, `datumHeightM`, and `datumLabel` for elevations. Verify the returned objects after approval.

## 3. Compose the layout

Call `drawing_compose_layout` with a unique `layoutName`, one to four generated `viewNames`, `paperFormat` (`A3`, `A2`, `A1`, `A0`, `ArchD`, or `Letter`), `orientation` (`Landscape` or `Portrait`), and the approved `scaleDenominator`. An optional `title` is printed in the titleblock. Omit the denominator only when automatic fitting was explicitly requested and approved.

Choose a matching `titleblockPreset` for A3, A1, or ArchD and provide `projectName`, `drawingTitle`, and `sheetNumber` when a production titleblock is required.

The planner reserves margins and a titleblock, searches non-overlapping detail arrangements, and converts physical lengths independently of model and page units. A requested scale that does not fit is rejected. Details show only their intended drawing, are set to the physical 1:N scale, and are locked. Review the returned paper dimensions, detail IDs, rectangles, and exact scales. Preserve `layoutId` for export; it identifies the page viewport, not a detail object.

Each of stages 1–3 runs as one synchronous CAD transaction. Do not place a model request or approval wait inside an Undo record. A failed stage does not undo earlier committed stages; retain its error and inspect the document before corrective work.

## 4. Export and verify the vector PDF

Call `drawing_export_pdf` with only the reviewed `layoutIds`, an absolute local `.pdf` `path` in an existing directory, and explicit `overwrite: false` by default. Review this exact destination and sheet selection with the user. The export tool always requires destructive-change approval, including in automatic execution mode. To replace an existing PDF, obtain explicit approval for `overwrite: true` at that destination.

The tool exports the selected pages through Rhino's vector PDF writer with print widths enabled, verifies a PDF header and nonzero bytes, and publishes through a temporary file in the same directory. If the destination changes during export, it preserves the racing file. Replacing an approved existing file briefly moves that file to a recovery path; the whole overwrite is not one indivisible filesystem operation. A retained `recoveryPath` or `temporaryPath` must be reported exactly so the user can recover the file.

File writes are outside CAD Undo. Never claim cancellation or Ctrl+Z removes an exported PDF. Report success only from a successful tool result, with the artifact path, byte count, SHA-256, exported layout names, and any retained recovery path. Preserve all errors and readback evidence. Native drawing appearance, clipping direction, print layout, and Ctrl+Z behavior still require inspection in Rhino; compilation and portable tests do not substitute for that inspection.
