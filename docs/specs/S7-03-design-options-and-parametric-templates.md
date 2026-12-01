# Spec S7-03: A/B/C Design Option Explorer & 4 Parametric Architectural Form-Finding Templates

**Status**: Ready after `S7-01` (Sprint 7 — Wave 2, parallel with `S7-02`)  
**Branch**: `feat/s7-03-options-and-parametric-templates` (base: `feat/s7-01-parametric-graph-engine`)  
**Dependencies**: `S7-01`  
**Target PR Scope**:
- `MikiRhino.sln` (register `src/MikiRhino.Tools.Options` & `tests/MikiRhino.Tools.Options.Tests`)
- `src/MikiRhino.Tools.Options/` (`Models/DesignOption.cs`, `Engines/DesignOptionStore.cs`, `OptionsToolDefinitions.cs`, `Localization/OptionsI18n.cs`, `MikiRhino.Tools.Options.csproj`)
- `src/MikiRhino.Host.Abstractions/Bridge/` (`DesignOptionContracts.cs`, `UiBridgeEnvelope.cs`)
- `src/MikiRhino.Plugin/` (`MikiRhino.Plugin.csproj`, `Host/OptionsToolsAdapter.cs`, `Host/InProcessCadTools.cs`, `UI/MikiRhinoPanel.Options.cs`, `UI/MikiRhinoPanel.cs`)
- `src/MikiRhino.Skills/` & `scripts/` (discover & package `skills/parametric/` alongside `skills/builtin/` without breaking existing packaging gates)
- `skills/parametric/` (`twisted-tower/`, `solar-courtyard/`, `waffle-canopy/`, `adaptive-facade/`, each with `SKILL.md`, `recipe.json`, `<slug>.ghx`)
- `ui/` (`src/bridge/protocol.ts`, `src/state/store.ts`, `src/components/OptionExplorerCard.ts`, `src/components/ChatTimeline.ts`, `src/styles/theme.css`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/optionExplorer.test.ts`)
- `tests/MikiRhino.Tools.Options.Tests/`

---

## 1. Objective

Combine MikiRhino's **multi-option architectural comparison workflow** with a **curated library of 4 validated parametric form-finding templates**, giving architects instant A/B/C option generation, metric comparison, live viewport switching, and atomic commit:
1. **A/B/C Design Option Explorer (`MikiRhino.Tools.Options` + `OptionExplorerCard.ts`)**: agents generate 2–4 candidate options (either parametric GH parameter variants or preview geometry sets), compare GFA/WWR/FAR/OpenBIM metrics side by side in chat, toggle viewport preview in 1 click, and atomically **Commit** the winner while discarding temporary previews.
2. **4 Architectural Parametric Form-Finding Templates (`skills/parametric/`)**: battle-tested, `S7-01`-validated `GhGraphRecipe` + `.ghx` + bilingual `SKILL.md` templates covering high-frequency architectural form-finding scenarios:
   - `twisted-tower` (Twisted / Tapered Tower Massing + Floor Slabs & Live GFA)
   - `solar-courtyard` (Stepped Solar & View-Corridor Courtyard Massing)
   - `waffle-canopy` (Parametric Structural Waffle / Rib Canopy & Skylight Shell)
   - `adaptive-facade` (Environment-Responsive Adaptive Louver & Facade Panelization)

---

## 2. Out of Scope & Architectural Redlines

- **Keep diff conflict footprint minimal with `S7-02`**: place Option Explorer host/UI logic in dedicated files (`OptionsToolsAdapter.cs`, `MikiRhinoPanel.Options.cs`, `OptionExplorerCard.ts`, `DesignOptionContracts.cs`), keeping edits to shared files (`UiBridgeEnvelope.cs`, `MikiRhinoPanel.cs`, `InProcessCadTools.cs`, `protocol.ts`, `store.ts`, `i18n/*`) strictly additive.
- **Zero `RhinoCommon`/`Grasshopper` references** in `MikiRhino.Tools.Options`.
- **Atomic Commit & Clean Discard**: `options_commit` MUST run inside a single `RhinoTransactionScope` (`UndoRecord`) behind `SafetyGate` (`DestructiveChange`) and remove temporary unchosen preview objects/layers cleanly; `options_discard` MUST restore pre-preview Rhino/GH state without leaving orphan objects.
- **Zero GPL/AGPL dependencies**; single-file UI gzip `< 200 KB`; 100% `en`/`zh-CN` key parity.

---

## 3. Exact Contracts & Specifications

### 3.1 `MikiRhino.Tools.Options` Engine & Tools
Pure `net8.0` assembly:
- **Models (`DesignOption.cs`)**:
  - `DesignOptionSet`: `string SetId`, `string Title`, `string? ActiveOptionId`, `bool IsResolved`, `IReadOnlyList<DesignOption> Options` (`2..4` items).
  - `DesignOption`: `string OptionId`, `string Code` (`"A"`, `"B"`, `"C"`, `"D"`), `string Title`, `string Summary`, `string? ThumbnailDataUrl` (validated `data:image/png;base64,` capped `<= 1 MB`), `DesignOptionMetrics Metrics` (`double? GfaM2`, `double? WwrPct`, `double? Far`, `int? OpenBimIssues`, `bool? EnvelopeCompliant`, `IReadOnlyDictionary<string, string>? CustomMetrics`), `DesignOptionSourceKind SourceKind` (`GrasshopperParameters | RhinoPreviewGeometry`), `string TargetId`, `IReadOnlyDictionary<string, double>? ParameterValues`, `IReadOnlyList<string>? PreviewObjectIds`.
- **`DesignOptionStore.cs`**:
  - Manages active/resolved option sets in memory, computes normalized comparison highlights (`BestGfaOptionId`, `LowestIssuesOptionId`, per-metric deltas vs. baseline Option A), validates transitions (`Preview` -> `Commit` or `Discard`; committed/discarded sets reject further preview switches cleanly).
- **Tools (`OptionsToolDefinitions.cs`)**:
  1. `options_present` (`ReadOnly: false`): registers an option set (2–4 options), computes deltas, and emits `designOptionsUpdated` to the UI.
  2. `options_preview` (`ReadOnly: false`): switches `ActiveOptionId` non-destructively (applies GH preview parameters safely via `GrasshopperToolsAdapter` or toggles `DisplayConduit` highlight/visibility for `RhinoPreviewGeometry`) and emits updated `designOptionsUpdated`.
  3. `options_commit` (`Destructive: true`): guarded by `SafetyGate`; commits the selected option via atomic `RhinoTransactionScope` (`UndoRecord`) and removes temporary unchosen preview geometry.
  4. `options_discard` (`ReadOnly: false`): restores original state and marks the option set discarded/resolved.

### 3.2 Bridge & `OptionExplorerCard.ts` UI
- **Bridge (`DesignOptionContracts.cs` & `ui/src/bridge/protocol.ts`)**:
  - Host -> UI: `designOptionsUpdated` (`DesignOptionSetPayload`, attached cleanly to `ChatMessage.designOptions` and live store).
  - UI -> Host: `previewDesignOption` (`{ setId, optionId }`), `commitDesignOption` (`{ setId, optionId }`), `discardDesignOptions` (`{ setId }`).
- **`OptionExplorerCard.ts`**:
  - Responsive comparison grid inside `ChatTimeline.ts` (horizontal on wider panels, neat stacked cards on narrow docked widths).
  - Displays `Code` badge (`A`/`B`/`C`), thumbnail (clickable to open `LightboxModal`), summary, key metric rows (`GFA`, `WWR`, `FAR`, `OpenBIM Issues`, `Envelope`) with best-metric highlight pill, active preview state indicator, **"Preview"** button, **"Commit"** button, and **"Discard All"** button.
  - Resolved sets render a clean locked banner (`Committed: Option B` or `Discarded`) with disabled preview/commit buttons.

### 3.3 4 Parametric Architectural Form-Finding Templates (`skills/parametric/`)
Each of the 4 folders under `skills/parametric/` (`twisted-tower`, `solar-courtyard`, `waffle-canopy`, `adaptive-facade`) MUST contain:
1. `SKILL.md`: bilingual (`name`, `name_zh`, `description`, `description_zh`), `executionMode: grasshopper`, `ghx: <slug>.ghx`, explicit parameter list (`name`, `label`, `label_zh`, `min`, `max`, `step`, `default`, `unit`), and architectural design guidance.
2. `recipe.json`: valid `S7-01` `GhGraphRecipe` JSON using the 5-stage structure (`01_inputs` -> `05_output`) and canonical components in `GhComponentCatalog` (e.g., `NumberSlider`, `ConstructPoint`, `Rectangle`, `Series`, `Rotate`, `Scale`, `Move`, `Loft`, `Extrude`, `Contour`, `Area`, `DivideSurface`, `CustomPreview`, `Python3Script` where specialized calculation is appropriate).
3. `<slug>.ghx`: deterministically compiled from `recipe.json` via `S7-01`'s `GhAutoLayoutEngine` + `GhGraphCompiler.CompileToGhx`.

Also wire `skills/parametric/` into `SkillCatalog` / host packaging (`scripts/build-yak.ps1`, `scripts/test-packaging.ps1`) so parametric templates show up in the Skills Explorer drawer and ship inside the `.yak` bundle without breaking existing packaging checks.

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Tools.Options.Tests/DesignOptionStoreTests.cs`:
   - Rejects `< 2` or `> 4` options, duplicate codes, invalid thumbnail payloads; computes metric deltas/best-in-class accurately; enforces `Preview` -> `Commit` / `Discard` state machine.
2. `tests/MikiRhino.Tools.Options.Tests/ParametricTemplatesValidationTests.cs`:
   - Loads ALL 4 `skills/parametric/*` folders (`twisted-tower`, `solar-courtyard`, `waffle-canopy`, `adaptive-facade`):
     - `SkillParser` loads every `SKILL.md` with valid bilingual fields & parameter metadata;
     - `GhRecipeValidator` passes every `recipe.json` with **0 errors**;
     - `GhAutoLayoutEngine` produces **0 overlapping bounding boxes**;
     - `GhGraphCompiler.CompileToGhx` matches the committed `<slug>.ghx` cleanly and round-trips through `GhxGraphParser`.
3. `tests/MikiRhino.Host.Tests/`:
   - `UiBridgeCodec` round-trips `designOptionsUpdated`, `previewDesignOption`, `commitDesignOption`, and `discardDesignOptions`.
4. `ui/tests/optionExplorer.test.ts` & `i18n.test.ts`:
   - `OptionExplorerCard` renders A/B/C options, metric highlights, triggers `previewDesignOption` / `commitDesignOption` / `discardDesignOptions`, and locks controls when resolved.
   - 100% `en`/`zh-CN` key parity.

---

## 5. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh8 --no-restore
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9 --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-packaging.ps1
```
- Zero compile warnings, zero errors on both `rh8` and `rh9`, Ubuntu + Windows CI green, packaging checks green, single-file UI gzip `< 200 KB`.
