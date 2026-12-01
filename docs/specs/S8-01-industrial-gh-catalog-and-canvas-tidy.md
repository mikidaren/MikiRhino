# Spec S8-01: Industrial GH Catalog (75+), Binary `.gh` Support & Messy-Canvas Auto-Tidy/Explain

**Status**: Ready to Execute (Sprint 8 — Wave 1, parallel with `S8-02` & `S8-03`)  
**Branch**: `feat/s8-01-gh-catalog-and-canvas-tidy` (base: `main`)  
**Dependencies**: Merged Sprint 7 (`S7-01` – `S7-03`)  
**Target PR Scope**:
- `src/MikiRhino.Tools.Grasshopper/` (`Engines/GhComponentCatalog.cs`, `Engines/GhBinaryArchiveReader.cs`, `Engines/GhxGraphParser.cs`, `Engines/GhCanvasTidyEngine.cs`, `Engines/GhGraphExplainer.cs`, `GrasshopperToolDefinitions.cs`, `Localization/GhI18n.cs`)
- `src/MikiRhino.Host.Abstractions/Bridge/` (`GhTidyContracts.cs` [new file], additive registration in `UiBridgeEnvelope.cs`)
- `src/MikiRhino.Plugin/` (`Host/GrasshopperCanvasTidier.cs` [new file], `Host/GrasshopperToolsAdapter.cs`, `UI/MikiRhinoPanel.GhWorkbench.cs`, `UI/MikiRhinoPanel.cs`)
- `ui/` (`src/components/GhWorkbenchView.ts`, `src/bridge/protocol.ts`, `src/bridge/hostBridge.ts`, `src/state/store.ts`, `src/styles/theme.css`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/ghWorkbench.test.ts`)
- `tests/MikiRhino.Tools.Grasshopper.Tests/` (`GhComponentCatalogTests.cs`, `GhBinaryArchiveReaderTests.cs`, `GhCanvasTidyAndExplainTests.cs`)

---

## 1. Objective

Bridge MikiRhino's parametric engine from clean greenfield graph synthesis to **industrial mastery over real-world legacy Grasshopper files**:
1. Expand `GhComponentCatalog` from ~30 starter components to **75+ verified native Rhino 8/9 Grasshopper components** with authentic `TypeGuid`s, port names, and `GhPortAccess` rules.
2. Add a pure `net8.0` **binary `.gh` archive reader** (`GhBinaryArchiveReader`) so architects and the agent can inspect both `.ghx` (XML) and binary `.gh` files deterministically without needing Rhino GUI open.
3. Ship **`gh_tidy_and_explain` + 1-click "Auto-Tidy & Explain"** inside GH Workbench: takes any messy, ungrouped, third-party GH graph, classifies nodes into canonical semantic stages, proposes descriptive slider/toggle names from downstream wiring, produces a non-overlapping Sugiyama re-layout + 5 color-coded `GH_Group` frames, and writes a crisp bilingual logic explanation (`en` / `zh-CN`).

---

## 2. Out of Scope & Architectural Redlines

- **ZERO invented or placeholder component GUIDs**: every entry in `GhComponentCatalog` MUST use genuine native Rhino 8/9 Grasshopper component `TypeGuid`s and authentic port names/access types verified against McNeel SDK / native GH component tables.
- **ZERO GPL/AGPL dependencies**: binary `.gh` parsing MUST use only standard .NET (`System.IO.Compression.GZipStream`, `BinaryReader`) — do NOT reference Grasshopper or `GH_IO.dll` outside `MikiRhino.Plugin`.
- **Gzip-bomb & DoS hard caps**: cap `.gh` compressed input size (`<= 20 MB`), decompressed stream length (`<= 50 MB`), chunk depth (`<= 32`), item count (`<= 100,000`), and string length (`<= 1 MB`) BEFORE allocating full buffers.
- **Guarded Canvas Mutation**: `gh_tidy_and_explain` with `applyLayout: false` is `ReadOnly` (plan + explain); applying tidy coordinates/groups/nicknames to a live GH document MUST pass `SafetyGate` (`Destructive: true`) and never break any existing wires or `InstanceGuid`s.
- **Minimal Conflict Hygiene**: Keep new bridge DTOs in `GhTidyContracts.cs` and host canvas tidying in `GrasshopperCanvasTidier.cs`; make only minimal additive changes to shared files (`UiBridgeEnvelope.cs`, `MikiRhinoPanel.cs`, `protocol.ts`, `hostBridge.ts`, `store.ts`, `en.ts`, `zh-CN.ts`).

---

## 3. Exact Contracts & Component Specifications

### 3.1 Expanded `GhComponentCatalog` (`>= 75` Verified Components)
Expand `BuiltIns()` in `src/MikiRhino.Tools.Grasshopper/Engines/GhComponentCatalog.cs` to at least **75 unique verified native components** across 5 families:
1. **Curves (`>= 15`)**: e.g., `Line`, `Polyline`, `Interpolate`, `Arc`, `Polygon`, `OffsetCurve`, `Fillet`, `JoinCurves`, `Explode`, `FlipCurve`, `Project`, `CurveLength`, `EndPoints`, `EvaluateCurve`, `PerpFrames` (alongside existing `Circle`, `Rectangle`, `DivideCurve`, `Contour`, `CurveParam`).
2. **Surfaces & Breps (`>= 16`)**: e.g., `ExtrudeAlong`, `CapHoles`, `SolidUnion`, `SolidDifference`, `SolidIntersection`, `OffsetSurface`, `Isotrim`, `EvaluateSurface`, `BoundingBox`, `Box2Pt`, `Pipe`, `Sweep1`, `Sweep2`, `RuledSurface`, `BrepWireframe`, `BrepClosestPoint` (alongside `BoundarySurfaces`, `BrepJoin`, `DeconstructBrep`, `DivideSurface`, `Extrude`, `Loft`, `Area`, `Volume`, `BrepParam`).
3. **Transforms (`>= 6`)**: `Orient`, `Mirror`, `LinearArray`, `RectangularArray`, `PolarArray`, `ScaleNU` (alongside `Move`, `Rotate`, `Scale`).
4. **Data Trees & Lists (`>= 12`)**: `ShiftList`, `CullPattern`, `CullIndex`, `Dispatch`, `Weave`, `FlipMatrix`, `PartitionList`, `ListLength`, `GraftTree`, `FlattenTree`, `SimplifyTree`, `CleanTree`, `Entwine` (alongside `ListItem`, `Merge`).
5. **Math, Vectors, Planes & Viz (`>= 18`)**: `Addition`, `Subtraction`, `Multiplication`, `Division`, `RemapNumbers`, `Bounds`, `SmallerThan`, `LargerThan`, `GateAnd`, `GateOr`, `UnitY`, `UnitZ`, `Vector2Pt`, `Amplitude`, `Distance`, `XYPlane`, `XZPlane`, `YZPlane`, `ConstructPlane`, `DeconstructPoint`, `ColorSwatch` (alongside `ConstructPoint`, `ConstructDomain`, `NumberSlider`, `BooleanToggle`, `Panel`, `Series`, `Range`, `UnitX`, `GeometryPipeline`, `CustomPreview`, `Python3Script`).

Enforce in `GhComponentCatalogTests.cs`: `Components.Count >= 75`, zero duplicate `CanonicalName` or `TypeGuid`, non-empty `Width`/`Height`, and valid port definitions on every entry.

### 3.2 Pure `net8.0` Binary `.gh` Archive Reader (`GhBinaryArchiveReader.cs`)
Implement a bounded binary `GH_IO` chunk parser in `src/MikiRhino.Tools.Grasshopper/Engines/GhBinaryArchiveReader.cs`:
- Detects `.gh` GZip header (`0x1F 0x8B`), decompresses safely with a hard running byte counter (`<= 50 MB`) to defeat zip/gzip bombs.
- Reads hierarchical `GH_IO` binary chunks (`Chunk` start/end markers, named string/int/double/bool/guid/pointF items) and extracts the equivalent `Definition` -> `DefinitionObjects` -> components, sliders (`Min`, `Max`, `Value`, `Decimals`), panels, toggles, parameter sources (`Source` GUIDs), groups, and pivots/bounds into `GhGraphSnapshot`!
- Integrate seamlessly into `GhxGraphParser` (`ParseBytes` / `ParseFile`) and `gh_inspect_graph` (accepting both `.ghx` and `.gh`, relaxing extension restriction cleanly while keeping size + traversal guards).

### 3.3 Messy-Canvas Auto-Tidy & Semantic Explainer (`GhCanvasTidyEngine.cs` & `GhGraphExplainer.cs`)
- **`GhCanvasTidyEngine.Plan(GhGraphSnapshot snapshot, bool renameGenericSliders = true)`** -> `GhTidyPlan`:
  - **Stage Classification**: assigns each component a canonical stage (`01_inputs`..`05_output`) based on node role/inputs/outputs & topological position (independent of whether `snapshot` originally had `GH_Group`s).
  - **Descriptive Slider/Parameter Renaming**: detects generic names (`"Number Slider"`, `"Slider"`, `"Panel"`, `"Boolean Toggle"`, single-letter defaults) and synthesizes concise human-readable names from immediate downstream target port + component (e.g. `Rotate -> Angle` => `"Rotation Angle"`, `Extrude -> Factor/Z` => `"Extrusion Height"`), returning `IReadOnlyList<GhNicknameSuggestion>` (`InstanceGuid`, `OldNickName`, `SuggestedNickName`). Already customized names (e.g. `"Tower_Height_m"`) are preserved!
  - **Sugiyama Re-Layout**: passes normalized DAG into `GhAutoLayoutEngine` to produce non-overlapping node `(X, Y)` positions + 5 stage `GH_Group` bounds (`Groups`, `NodeMoves`).
- **`GhGraphExplainer.Explain(GhGraphSnapshot snapshot, GhTidyPlan? tidy = null, string locale = "en")`** -> `GhGraphExplanation`:
  - Bilingual (`en` & `zh-CN`) deterministic structural explanation containing: `Overview`, `KeyInputs` (sliders/toggles/Rhino refs), `StageBreakdown` (nodes per stage), `OutputTargets`, `DiagnosticsSummary` (errors/warnings + slow bottlenecks), and `MarkdownSummary` (capped `<= 16 KB`).

### 3.4 Tool, Host & Workbench UI Integration
- **`GrasshopperToolDefinitions.cs`**:
  - Update `gh_inspect_graph` schema/docs to accept both `.gh` and `.ghx` paths (`ghxPath` retained for backwards compatibility, plus optional `ghPath`).
  - Add `gh_tidy_and_explain` (`ghDocumentId` or `ghPath`/`ghxPath`, optional `applyLayout` default `false`, optional `renameGenericSliders` default `true`): always runs `GhCanvasTidyEngine` + `GhGraphExplainer`; when `applyLayout == true`, routes through `SafetyGate` (`Destructive: true`) and applies re-layout, stage `GH_Group`s, and suggested nicknames on the live GH canvas via `GrasshopperCanvasTidier`.
- **Bridge & `GhWorkbenchView.ts`**:
  - UI -> Host: `ghTidyCanvas` (`{ ghDocumentId, applyLayout, renameGenericSliders }`)
  - Host -> UI: `ghCanvasExplained` (`{ ghDocumentId, applied, markdownSummary, movedCount, renamedCount, groupCount }`)
  - Add **"Auto-Tidy & Explain"** button + explanation summary banner inside `GhWorkbenchView.ts` (strictly XSS-safe `.textContent` rendering, zero raw `innerHTML`).

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Tools.Grasshopper.Tests/GhComponentCatalogTests.cs`: asserts `>= 75` components, unique `TypeGuid`s/names, valid dimensions & ports, plus representative lookup checks across Curve/Brep/Transform/Tree/Math.
2. `tests/MikiRhino.Tools.Grasshopper.Tests/GhBinaryArchiveReaderTests.cs`: parses programmatic GZip `GH_IO` binary `.gh` fixtures cleanly into `GhGraphSnapshot` (nodes, sliders, wires, groups), rejects gzip bombs (`> 50 MB`) and corrupted/truncated chunks cleanly without unbounded allocation.
3. `tests/MikiRhino.Tools.Grasshopper.Tests/GhCanvasTidyAndExplainTests.cs`: verifies messy ungrouped snapshot receives 5 semantic stages, non-overlapping Sugiyama positions, generic slider rename suggestions without overwriting custom names, and bilingual `en`/`zh-CN` explanations.
4. `ui/tests/ghWorkbench.test.ts` & `i18n.test.ts`: clicking **Auto-Tidy & Explain** dispatches `ghTidyCanvas`; `ghCanvasExplained` renders escaped text (verifying XSS `<script>` string renders literally); 100% `en`/`zh-CN` parity; gzip `< 200 KB`.

---

## 5. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh8 --no-restore
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9 --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
```
Zero compile warnings, zero errors on both `rh8` and `rh9`, Ubuntu + Windows CI green, single-file UI gzip `< 200 KB`.
