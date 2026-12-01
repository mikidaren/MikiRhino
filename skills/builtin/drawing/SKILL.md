---
id: drawing-pack
name: Drawing Preparation
nameZh: 图纸准备
version: 1.0.0
slashCommand: /drawing
description: Plan sections, organize Make2D output, and prepare checked layouts and PDF export instructions.
descriptionZh: 规划剖面、组织 Make2D 输出，并准备经过核验的布局与 PDF 导出说明。
executionMode: prompt
readOnly: false
rhinoVersions: ["8", "9"]
tags: ["drawing", "sections", "layout", "pdf"]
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

License: MIT. This is a portable planning and guidance skill. It does not implement or execute PDF export, Make2D commands, or Grasshopper graph edits during loading.

## Establish the drawing basis

Inspect the explicitly bound document, its runtime serial, units, absolute tolerance, named views, layers, and selected objects. All future scripts must bind `__rhino_doc__`; never infer the target from implicit document state. Ask for the required drawing scope, sections, sheet size, scale, units, annotation convention, and output destination when those facts are missing.

Record the exact design basis and a stable project plan. Obtain explicit approval of scale and dimensional assumptions; a generic answer or automatic execution mode does not approve them. Do not change document units, tolerance, model geometry, or existing sheets without the corresponding approval.

## Sections and Make2D organization

Identify section planes, clipping extents, target object IDs, and the source view before suggesting an operation. Prefer exact NURBS-compatible curves and inspect curve closure, joins, and section boundaries. Distinguish cut edges, visible edges, hidden lines, annotations, and reference geometry on named output layers. Preserve source geometry and its object IDs; do not silently flatten or replace the model.

Preview proposed additions, modifications, and deletions using green, amber, and red. Present existing output that would be overwritten and require destructive-change approval. Future modifying operations must use an atomic undo transaction with cleanup on exceptions or cancellation. If a required host tool is unavailable, say which operation remains pending instead of claiming it ran.

## Layout and export checks

Verify sheet dimensions, detail viewport scale, clipping, orientation, lineweights, and annotation units by tool readback. Use an explicit scale denominator; never assume that model millimetres equal paper millimetres. Check that the intended layers and objects are visible in the target detail view.

For `stage=export`, provide a reviewed export plan with destination, sheet selection, scale, and overwrite policy. Actual PDF export belongs to a later host capability and must not be fabricated by this guidance pack. Retain verification evidence and tool errors, and report a deliverable as exported only after an executing host tool confirms both the output and relevant checks.
