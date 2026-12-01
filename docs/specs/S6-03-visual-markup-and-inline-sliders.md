# Spec S6-03: Visual Sketch-to-Edit Viewport Markup Canvas & Inline Interactive Parameter Sliders

**Status**: Ready after `S6-01` merges (Sprint 6 — Wave 2)  
**Dependencies**: `S6-01`  
**Target PR Scope**: `ui/` (`ViewportMarkupModal.ts`, `InlineSliderCard.ts`, `Composer.ts`, `ChatTimeline.ts`, `protocol.ts`, `store.ts`, `i18n/*`), `src/MikiRhino.Host.Abstractions/Bridge/UiBridgeEnvelope.cs`, `src/MikiRhino.Agent/Session/ModelingSession.cs` (multimodal annotated image + camera note injection), `src/MikiRhino.Plugin/UI/MikiRhinoPanel.cs` (`captureForMarkup`, `applyParameters`), `tests/MikiRhino.Host.Tests/MarkupAndSlidersBridgeTests.cs`, `ui/tests/markupAndSliders.test.ts`.

---

## 1. Objective

Deliver two flagship Human-in-the-Loop visual interaction upgrades inside the docked MikiRhino panel:
1. **Visual Sketch-to-Edit Markup (`ViewportMarkupModal`)**: Architects capture the current Rhino viewport, draw redline annotations (freehand pen, rectangle, arrow, text callout) on an HTML5 `<canvas>`, and attach the composited image + camera metadata directly to their multimodal prompt.
2. **Inline Interactive Parameter Sliders (`InlineSliderCard`)**: Parameterized Grasshopper definitions or Python skills render interactive sliders directly inside chat cards with live numeric readouts, debounced preview updates, and an explicit **Apply** button.

---

## 2. Out of Scope

- Do NOT introduce external canvas/drawing npm dependencies (use pure standard HTML5 Canvas 2D API, zero extra licenses).
- Do NOT auto-commit geometry changes on every slider drag tick without respecting `SafetyGate` / atomic Undo.

---

## 3. Exact Protocol & Component Contracts

### 3.1 Typed Bridge Extensions (`UiBridgeEnvelope.cs` & `ui/src/bridge/protocol.ts`)
- **UI -> Host (`UiToHostRequest`)**:
  - `CaptureForMarkupRequest` (`"captureForMarkup"`): `{ Width?: number, Height?: number }` (bounded `320..1280` x `240..960`).
  - Update `SendPromptRequest` with optional `AnnotatedViewportImage?: string` (data URL PNG bounded `<= 4 MB`), `MarkupNote?: string`, `CameraSummary?: string`.
  - `ApplyParametersRequest` (`"applyParameters"`): `{ CardId: string, TargetKind: "Grasshopper" | "PythonSkill", TargetId: string, Values: Dictionary<string, double>, Commit: bool }`.
- **Host -> UI (`HostToUiEvent`)**:
  - `MarkupCapturedEvent` (`"markupCaptured"`): `{ ViewportName: string, CameraSummary: string, ImageDataUrl: string }`.
  - `ParameterControlsEvent` (`"parameterControls"`): `{ CardId: string, Title: string, TargetKind: "Grasshopper" | "PythonSkill", TargetId: string, Controls: ParameterControlItem[] }` where each item has `{ Name: string, Label: string, Min: double, Max: double, Step: double, Value: double, Unit?: string }`.

### 3.2 Frontend UI (`ui/`)
- **`src/components/ViewportMarkupModal.ts`**:
  - Tools: `pen`, `box`, `arrow`, `text`, colors (`#ef4444`, `#f59e0b`, `#06b6d4`), `Undo`, `Clear`, `Cancel`, `Attach to Prompt`.
  - Pure stroke-list architecture (every stroke stored as typed model object so Undo/Clear redraws cleanly over the base viewport image and exports a single composited PNG data URL!).
  - `Composer.ts` adds **"Sketch Viewport"** button and renders an attachment thumbnail preview pill (with remove `×` button) once attached.
- **`src/components/InlineSliderCard.ts`**:
  - Renders inside `ChatTimeline.ts` for committed messages carrying `parameterControls`.
  - Clamps slider inputs to `[Min, Max]`, displays current value + unit, emits debounced (`~250ms`) `applyParameters(..., commit: false)` preview updates and explicit `applyParameters(..., commit: true)` on **Apply** click.
- Update `en.ts` and `zh-CN.ts` maintaining 100% key parity.

### 3.3 Host & Agent Integration
- `MikiRhinoPanel.cs` handles:
  - `CaptureForMarkupRequest`: captures active viewport + camera eye/target summary via `RhinoCadHost` -> emits `MarkupCapturedEvent`.
  - `SendPromptRequest` with `AnnotatedViewportImage`: validates `data:image/png;base64,` prefix & size cap, passes image part + `CameraSummary` + `MarkupNote` cleanly into `ModelingSession`.
  - `ApplyParametersRequest`: routes `Grasshopper` to `GrasshopperToolsAdapter` (`gh_set_parameters`) or `PythonSkill` to `InProcessCadTools.InvokePythonSkillAsync`, respecting `SafetyGate` when `Commit == true`.

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Host.Tests/MarkupAndSlidersBridgeTests.cs`:
   - `UiBridgeCodec` round-trips `CaptureForMarkupRequest`, `MarkupCapturedEvent`, `ApplyParametersRequest`, `ParameterControlsEvent`, and `SendPromptRequest` with `AnnotatedViewportImage`.
   - Rejects oversized or non-image `AnnotatedViewportImage` payloads cleanly.
2. `ui/tests/markupAndSliders.test.ts`:
   - Stroke stack add/undo/clear determinism.
   - Attaching & clearing markup image in `store` (`SendPromptRequest` includes image once and clears draft attachment on submit).
   - `InlineSliderCard` clamps out-of-range values and dispatches `applyParameters` with `commit: false` vs `commit: true`.
   - `i18n.test.ts` confirms 100% `en`/`zh-CN` key parity.

---

## 5. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, single-file UI gzip remains `< 200 KB`, all `.NET` & `Vitest` tests pass.
