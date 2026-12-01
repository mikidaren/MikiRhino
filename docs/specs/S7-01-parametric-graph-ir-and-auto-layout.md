# Spec S7-01: Parametric Graph IR, Auto-Layout Compiler & Parametric-First Mode

**Status**: Ready to Execute (Sprint 7 — Wave 1)  
**Branch**: `feat/s7-01-parametric-graph-engine` (base: `main`)  
**Dependencies**: None beyond merged `main` (`S2-04` + `S6-03`)  
**Target PR Scope**:
- `src/MikiRhino.Tools.Grasshopper/` (`Models/GhGraphRecipe.cs`, `Models/GhGraphSnapshot.cs`, `Engines/GhComponentCatalog.cs`, `Engines/GhRecipeValidator.cs`, `Engines/GhAutoLayoutEngine.cs`, `Engines/GhGraphCompiler.cs`, `GrasshopperToolDefinitions.cs`, `Localization/GhI18n.cs`)
- `src/MikiRhino.Agent/` (`Session/ModelingSession.cs`, `Localization/AgentI18n.cs`)
- `src/MikiRhino.Host.Abstractions/` (`Bridge/UiBridgeEnvelope.cs`)
- `src/MikiRhino.Plugin/` (`Host/GrasshopperGraphBuilder.cs`, `Host/GrasshopperToolsAdapter.cs`, `Host/InProcessCadTools.cs`, `UI/MikiRhinoPanel.cs`)
- `skills/builtin/grasshopper/SKILL.md`
- `ui/` (`src/bridge/protocol.ts`, `src/state/store.ts`, `src/components/Composer.ts`, `src/styles/theme.css`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/`)
- `tests/MikiRhino.Tools.Grasshopper.Tests/`, `tests/MikiRhino.Agent.Tests/`

---

## 1. Objective

Elevate MikiRhino's Grasshopper engine from raw parameter/script patching into a **declarative, statically validated, auto-laid-out parametric graph synthesizer** paired with a **Parametric-First Mode** toggle in the Composer:
1. Replace raw LLM GUID guessing and spaghetti wiring with a strongly typed **`GhGraphRecipe`** Intermediate Representation (pure `net8.0`, zero `RhinoCommon`/`Grasshopper` dependency).
2. Validate port names, DAG acyclicity, slider bounds, and Data Tree fan-in compatibility **before** touching Rhino/Grasshopper.
3. Run deterministic **Sugiyama-style layered auto-layout** that groups nodes into clean left-to-right color-coded `GH_Group` stages (`01 Inputs -> 02 Massing/Form -> 03 Facade/Detail -> 04 Metrics -> 05 Output`) with zero overlapping bounding boxes.
4. Compile recipes both into deterministic portable `.ghx` files (round-trippable via `GhxGraphParser`) and live Grasshopper canvas builds/patches (`gh_build_graph`, `gh_patch_graph`, `gh_bake_outputs`), emitting live inline `ParameterControlsEvent` cards for immediate sculpting.
5. Add a **Parametric Mode** toggle chip in `Composer.ts` (`ParametricMode`) so architects default to live editable GH graphs rather than dead one-off Python Breps during form-finding.

---

## 2. Out of Scope & Architectural Redlines

- **Zero `RhinoCommon` / `Grasshopper` / `Eto` references** outside `MikiRhino.Plugin`. All IR models, `GhComponentCatalog`, `GhRecipeValidator`, `GhAutoLayoutEngine`, and `GhGraphCompiler` MUST stay pure `net8.0` and test cleanly on Ubuntu + Windows CI.
- **Zero `Rhino.AI.RhinoAIHost` / `_MCPStart` coupling**. Live GH canvas construction uses late-bound reflection inside `MikiRhino.Plugin` (`GrasshopperGraphBuilder`) safely degrading when GH GUI is absent (headless/CI).
- **Zero GPL/AGPL dependencies**; zero XXE or unsafe XML formatting.
- **Preserve backwards compatibility** on `GhGraphSnapshot`, `GhComponent`, `ModelingRunOptions`, and `SendPromptRequest` defaults so existing tests remain green.

---

## 3. Exact Contracts & Component Design

### 3.1 Declarative Parametric IR (`src/MikiRhino.Tools.Grasshopper/Models/GhGraphRecipe.cs`)
Pure `net8.0` immutable records with JSON serialization (`System.Text.Json`):
- **`GhGraphRecipe`**:
  - `string RecipeVersion` (`"1.0"`)
  - `string Name`
  - `string Description`
  - `IReadOnlyList<GhRecipeStage>? Stages` — defaults to canonical 5 architectural stages when omitted:
    1. `01_inputs` (`Inputs`, `#1e40af`)
    2. `02_massing` (`Massing / Form`, `#047857`)
    3. `03_facade` (`Facade / Detail`, `#0f766e`)
    4. `04_metrics` (`Metrics`, `#b45309`)
    5. `05_output` (`Output`, `#6d28d9`)
  - `IReadOnlyList<GhRecipeNode> Nodes`
  - `IReadOnlyList<GhRecipeWire> Wires`
  - `IReadOnlyList<GhBakeTarget>? BakeTargets`
- **`GhRecipeNode`**:
  - `string Id` (slug `^[a-zA-Z0-9_-]{1,64}$`)
  - `string Component` (canonical catalog name, e.g., `NumberSlider`, `BooleanToggle`, `Panel`, `ConstructPoint`, `Rectangle`, `Circle`, `Series`, `Range`, `ConstructDomain`, `Extrude`, `Move`, `Rotate`, `Scale`, `Loft`, `BoundarySurfaces`, `Contour`, `BrepJoin`, `DeconstructBrep`, `DivideCurve`, `DivideSurface`, `ListItem`, `Merge`, `Area`, `Volume`, `CurveParam`, `BrepParam`, `GeometryPipeline`, `CustomPreview`, `Python3Script`)
  - `string StageId`
  - `string NickName`
  - `GhSliderSpec? Slider` (`double Min`, `double Max`, `double Value`, `int Decimals = 1`, `string? Unit = null`)
  - `bool? ToggleValue`
  - `string? PanelText`
  - `string? ScriptCode`
  - `GhRhinoBinding? RhinoBinding` (`GhBindingKind Kind`: `Selection | LayerName | ObjectIds`, `string? LayerName`, `IReadOnlyList<string>? ObjectIds`)
- **`GhRecipeWire`**:
  - `string FromNodeId`, `string FromOutput`
  - `string ToNodeId`, `string ToInput`
  - `GhTreeModifier TreeModifier` (`None | Flatten | Graft | Simplify`)
- **`GhBakeTarget`**:
  - `string NodeId`, `string OutputName`, `string LayerName`, `string? DisplayColorHex`

### 3.2 Canonical Component Catalog (`GhComponentCatalog.cs`)
Maps canonical component names to deterministic metadata (`TypeGuid` matching Rhino 8/9 Grasshopper standard components, default `Size` width/height in canvas pixels for layout collision avoidance, typed input ports `PortName` + `ValueType` + `IsListByDefault`, typed output ports). Supports safe custom/plugin components ONLY when explicitly enabled or mapped, rejecting arbitrary unknown GUID hallucinations by default.

### 3.3 Static Validator (`GhRecipeValidator.cs`)
Validates any `GhGraphRecipe` and returns `GhRecipeValidationResult` (`bool IsValid`, `IReadOnlyList<GhRecipeIssue> Errors`, `IReadOnlyList<GhRecipeIssue> Warnings`):
- Errors (hard fail before GH invocation):
  - `RecipeVersion != "1.0"` or empty `Nodes`;
  - Duplicate or malformed `Node.Id`;
  - Bounded caps exceeded (`> 200` nodes or `> 400` wires);
  - Unknown `Component` not present in `GhComponentCatalog`;
  - Missing `StageId` not declared in effective stages;
  - Invalid `Slider` (`Min >= Max`, `Value < Min` or `Value > Max` if strict, `Decimals < 0 || Decimals > 6`, `NaN`/`Infinity`);
  - Wire referencing missing `FromNodeId` / `ToNodeId` or unknown `FromOutput` / `ToInput` port name on the resolved component;
  - Graph cycle detected via topological sort (Kahn's algorithm / DFS).
- Warnings (actionable diagnostics returned cleanly):
  - Unused slider/node disconnected from downstream consumers;
  - Likely Data Tree mismatch (e.g., wiring list-producing node `Series` / `DivideCurve` / `Contour` directly into multi-input transform/loft port alongside another multi-branch source without explicit `Graft`/`Flatten`).

### 3.4 Sugiyama Auto-Layout Engine (`GhAutoLayoutEngine.cs`)
Computes `GhLayoutPlan` (`IReadOnlyDictionary<string, GhNodeBounds> Nodes`, `IReadOnlyList<GhStageGroupBounds> Groups`):
- Assigns column index strictly monotone by stage index first, then topological depth within the stage so wires ALWAYS flow left-to-right across stages and within stages.
- Applies deterministic barycenter crossing minimization within each column.
- Assigns `(X, Y, Width, Height)` per node with configurable horizontal/vertical padding, plus padded `GH_Group` rectangles enclosing all nodes of each non-empty `StageId` (with stage title and hex color).
- Guarantees **zero overlapping node bounding boxes** across arbitrary DAGs up to 200 nodes.

### 3.5 Graph Compiler (`.ghx` & Live Plan) (`GhGraphCompiler.cs`)
- `CompileToGhx(GhGraphRecipe recipe, GhLayoutPlan layout)`: emits canonical `.ghx` XML (`Archive` schema compatible with existing `GhxGraphParser`), encoding every component's `InstanceGuid` (deterministic UUIDv5-style hash of `Name + Node.Id` so re-builds stay stable), `TypeGuid`, `NickName`, `Pivot`/`Bounds`, sliders (`Min`, `Max`, `Value`, `Decimals`), panels, script sources, explicit `GH_Group` objects, and wires with `Flatten`/`Graft`/`Simplify` mappings.
- `CompileToLivePlan(GhGraphRecipe recipe, GhLayoutPlan layout)`: produces serializable `GhLiveBuildPlan` for `GrasshopperGraphBuilder` inside `MikiRhino.Plugin`.
- Must round-trip: `GhxGraphParser.Parse(compiler.CompileToGhx(...))` preserves node count, wire count, slider domains, nicknames, and zero parse errors.

### 3.6 Enriched `GhGraphSnapshot` Telemetry (`Models/GhGraphSnapshot.cs`)
Extend `GhComponent` (keeping all existing positional/optional defaults backwards-compatible!) with optional fields:
- `string? StageId = null`, `string? StageTitle = null`
- `double? X = null`, `double? Y = null`
- `double? SolveTimeMs = null`
- `GhComponentHealth Health = GhComponentHealth.Ok` (`Ok`, `Warning`, `Error`)
- `IReadOnlyList<string>? OutputTreeBadges = null` (e.g., `["{0;0} x 24 Brep"]`)
- `IReadOnlyList<string>? UpstreamNodeIds = null`
Update `GhxGraphParser` to populate coordinates (`X`, `Y`), stage hints (from enclosing `GH_Group` nicknames when present), and upstream IDs cleanly.

### 3.7 New Grasshopper Tools (`GrasshopperToolDefinitions.cs` & `GrasshopperToolsAdapter.cs`)
Add 3 schema-validated tools (all `Destructive: true`, behind `SafetyGate`):
1. `gh_build_graph`: accepts `recipe` (`GhGraphRecipe` JSON), optional `exportPath` (workspace-relative `.ghx`, rejects traversal), optional `openInLiveGh` (default `true` when host GH available). Validates -> Auto-layouts -> Compiles `.ghx` and/or builds live GH document via `GrasshopperGraphBuilder` -> emits `ParameterControlsEvent` for recipe sliders. Returns structured JSON summary + validation warnings + `ghDocumentId`.
2. `gh_patch_graph`: accepts `ghDocumentId` (or `ghxPath`), `operations` array (`addNode`, `removeNode`, `addWire`, `removeWire`, `setTreeModifier`, `updateSliderDomain`, `updateScript`) -> re-validates + re-layouts affected stages -> patches live GH or `.ghx`.
3. `gh_bake_outputs`: accepts `ghDocumentId`, optional `nodeTargets`, optional `targetLayer` (`maxLength: 256`) -> bakes generated preview geometry into explicit Rhino layers inside a single atomic `RhinoTransactionScope` (`UndoRecord`) -> returns baked Rhino object GUIDs + counts.

### 3.8 Parametric-First Mode (`ParametricMode`)
- **`UiBridgeEnvelope.cs` & `ui/src/bridge/protocol.ts`**: add optional `bool ParametricMode = false` (`parametricMode?: boolean`) on `SendPromptRequest`. Keep backwards-compatible with existing tests & callers that omit it.
- **`Composer.ts` & `store.ts`**: add a crisp **`Parametric`** toggle pill next to the Architectural Mode toggle (localized in `en.ts` and `zh-CN.ts`, 100% key parity), persisted in store state, included in `sendPrompt`.
- **`ModelingSession.cs` & `AgentI18n`**: add `bool ParametricMode = false` to `ModelingRunOptions`. When `true`, prepend localized `session.parametricPrompt` instructing the model to prefer `gh_build_graph` / `gh_patch_graph` / `skills/parametric/*` + interactive slider emission for form-finding, massing, facade, and canopy tasks unless the user explicitly asks for direct Rhino geometry.
- **`skills/builtin/grasshopper/SKILL.md`**: document `gh_build_graph`, `gh_patch_graph`, `gh_bake_outputs`, and Parametric-First workflow rules.

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Tools.Grasshopper.Tests/GhGraphIrAndLayoutTests.cs`:
   - `GhRecipeValidator` catches unknown component, missing port, invalid slider domain, cycle in DAG, cap limits, and emits Data Tree mismatch warning.
   - `GhAutoLayoutEngine` produces deterministic coordinates with **zero overlapping node bounding boxes** across a multi-stage DAG (15+ nodes, cross-stage wires) and properly encloses stage `GH_Group` boxes.
   - `GhGraphCompiler.CompileToGhx` escapes XML entities safely, preserves `Flatten`/`Graft`/`Simplify` + sliders + groups, and round-trips through `GhxGraphParser`.
   - `GhPatchPlan` / `gh_build_graph` / `gh_patch_graph` schema & validation unit coverage.
2. `tests/MikiRhino.Agent.Tests/ParametricModeSessionTests.cs`:
   - Verifies `ModelingRunOptions.ParametricMode == true` injects localized `session.parametricPrompt` into system prompt while `false` preserves original behavior.
3. `tests/MikiRhino.Host.Tests/`:
   - `UiBridgeCodec` round-trips `SendPromptRequest` with and without `ParametricMode`.
4. `ui/tests/parametricMode.test.ts` & `i18n.test.ts`:
   - Composer toggles `parametricMode` and sends it in `sendPrompt`; 100% `en`/`zh-CN` parity.

---

## 5. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh8 --no-restore
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9 --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
```
- Zero compile warnings, zero errors on both `rh8` and `rh9`, Ubuntu + Windows CI green, single-file UI gzip `< 200 KB`.
