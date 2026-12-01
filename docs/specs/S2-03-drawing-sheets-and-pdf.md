# Spec S2-03: `/drawing` 2D Section Cuts, Make2D, Sheet Layouts & Vector PDF Engine

**Status**: Ready after `S2-01` merges (Sprint 2 — Wave 2, parallel with `S2-02` & `S2-04`)  
**Dependencies**: `S2-01`  
**Target PR Scope**: `src/MikiRhino.Tools.Drawing` (pure `net8.0`), `tests/MikiRhino.Tools.Drawing.Tests`, `MikiRhino.Plugin` tool adapter wiring, `skills/builtin/drawing/SKILL.md`, `MikiRhino.sln`.

---

## 1. Objective

Deliver deterministic commercial parity with Reer AI's `/drawing` pipeline: cut sections/plans, generate clean Make2D geometry with architectural line-weights, compose scaled paper layouts, and export verified vector PDFs — backed by a pure `net8.0` sheet-planning & style engine (`MikiRhino.Tools.Drawing`).

---

## 2. Out of Scope

- Do NOT alter `MikiRhino.Providers`, `MikiRhino.Agent`, or `ui/`.
- Do NOT put `RhinoCommon` references inside `src/MikiRhino.Tools.Drawing`.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Tools.Drawing/
    MikiRhino.Tools.Drawing.csproj          # net8.0 -> Core, Host.Abstractions (ZERO RhinoCommon)
    Models/
      PaperFormat.cs                        # A3, A2, A1, A0, ArchD, Letter (+ Landscape/Portrait mm dimensions)
      DrawingScale.cs                       # Standard scales (1:20, 1:50, 1:100, 1:200, 1:500) + unit-to-paper math
      LineWeightPreset.cs                   # Cut, Visible, Hidden, Silhouette, Centerline, Annotation (mm print width + RGB)
      SheetCompositionPlan.cs               # Page size, margins, titleblock box, packed DetailPlacement rectangles
    Engines/
      LineStyleTable.cs                     # Resolves preset -> layer subpaths & print properties
      SheetLayoutPlanner.cs                 # Computes optimal scale + non-overlapping detail view bounds on paper
      PdfOutputGuard.cs                     # Validates .pdf extension, directory existence, and overwrite policy
tests/
  MikiRhino.Tools.Drawing.Tests/
    LineStyleTableTests.cs
    SheetLayoutPlannerTests.cs
    PdfOutputGuardTests.cs
```

### RhinoCommon Tool Bindings in `src/MikiRhino.Plugin/Host/DrawingToolsAdapter.cs`
Register 4 deterministic tools in `InProcessCadTools`:
1. `drawing_create_section_cut` (`readOnly: false`, atomic `RhinoTransactionScope`): creates a named `ClippingPlane` for a horizontal plan cut (`plane = "xy"`, `elevationM`) or vertical section (`plane = "xz"` / `"yz"`, `offsetM`, `direction`).
2. `drawing_generate_make2d` (`readOnly: false`, atomic `RhinoTransactionScope`): runs `Rhino.Geometry.HiddenLineDrawing` from specified named view/clipping plane, places 2D curves onto structured `Drawing::<ViewName>::Cut|Visible|Hidden|Silhouette` layers using `LineStyleTable` print widths and colors.
3. `drawing_compose_layout` (`readOnly: false`, atomic `RhinoTransactionScope`): uses `SheetLayoutPlanner` to create a `RhinoPageView` at requested `PaperFormat`, adds locked scaled `DetailView`s (`1:N`) and titleblock frame/text.
4. `drawing_export_pdf` (`readOnly: false`, `PdfOutputGuard` check): exports specified layout(s) using `Rhino.FileIO.FilePdf`, refuses overwriting an existing file unless `overwrite: true` was explicitly approved, and verifies the exported `.pdf` exists and has size > 0 bytes.

Update `skills/builtin/drawing/SKILL.md` to guide the 4-stage workflow cleanly.

---

## 4. Required Unit Tests (`tests/MikiRhino.Tools.Drawing.Tests`)

- `LineStyleTableTests`: verifies all architectural layer roles map to valid positive print widths (`Cut > Visible > Hidden`) and deterministic layer names.
- `SheetLayoutPlannerTests`: verifies paper dimensions (`A1 = 841x594 mm`, `ArchD = 914.4x609.6 mm`), scale-to-extent fit calculations (mm vs m model units), and non-overlapping detail view packing for 1, 2, and 4 views.
- `PdfOutputGuardTests`: rejects empty/non-`.pdf` paths, rejects overwriting existing files when `overwrite = false`, accepts clean target paths.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new Drawing tests passing.
