# Spec S7-02: Visual GH Workbench UI, Click-to-Heal Diagnostics & Save-as-Skill

**Status**: Ready after `S7-01` (Sprint 7 — Wave 2)  
**Branch**: `feat/s7-02-gh-workbench-ui` (base: `feat/s7-01-parametric-graph-engine`)  
**Dependencies**: `S7-01`  
**Target PR Scope**:
- `src/MikiRhino.Host.Abstractions/Bridge/` (`GhWorkbenchContracts.cs`, `UiBridgeEnvelope.cs`)
- `src/MikiRhino.Tools.Grasshopper/` (`Engines/GhSkillExporter.cs`, `Localization/GhI18n.cs`)
- `src/MikiRhino.Plugin/` (`UI/MikiRhinoPanel.GhWorkbench.cs`, `UI/MikiRhinoPanel.cs`, `Host/GrasshopperToolsAdapter.cs`)
- `ui/` (`src/bridge/protocol.ts`, `src/state/store.ts`, `src/components/HeaderBar.ts`, `src/components/GhWorkbenchView.ts`, `src/main.ts`, `src/styles/theme.css`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/`)
- `tests/MikiRhino.Host.Tests/GhWorkbenchBridgeTests.cs`, `tests/MikiRhino.Tools.Grasshopper.Tests/GhSkillExporterTests.cs`, `ui/tests/ghWorkbench.test.ts`

---

## 1. Objective

Deliver a dedicated **Visual GH Workbench** tab inside the MikiRhino docked panel (`Chat | GH Workbench`) that turns Grasshopper automation from opaque chat text into a visual, interactive parametric studio superior to Reer AI:
1. **Pure Lightweight SVG Stage Pipeline / Mini Node Map**: displays ordered stages (`01 Inputs` -> `05 Output`), curved wires, live node health (**Green OK / Amber Warning / Red Error**), Data Tree branch badges (`{0;0} × 24`), and per-node solve time hotspots (ms).
2. **Click-to-Heal Diagnostics**: clicking any warning/error node shows its error details + upstream inputs and provides a 1-click **"Diagnose & Auto-Fix"** button that launches a targeted repair turn (`ghDiagnoseNode`).
3. **HDA-Style Grouped Parameter Control Deck**: groups recipe/GH sliders and toggles by stage, drives live debounced viewport preview (`S6-03`) + 3D Spatial HUD updates (`S6-01`), and exposes synchronized metric readouts (GFA, WWR, solve ms).
4. **1-Click Bake to Layer & 1-Click Save as Miki Skill**: bake active outputs into Rhino layers with atomic Undo via `SafetyGate`, or package the active GH workflow cleanly into `.miki-rhino/skills/<slug>/` (`.ghx` + `SKILL.md`) for team reuse.

---

## 2. Out of Scope & Architectural Redlines

- **ZERO external diagram/graph/canvas npm packages** (no React Flow, Cytoscape, D3, ElkJS, Konva). Render with pure vanilla TypeScript + standard `document.createElementNS("http://www.w3.org/2000/svg", ...)` so bundle stays lean (`dist/index.html` gzip `< 200 KB`).
- **Strict XSS-Safe DOM Rendering**: NEVER assign raw untrusted strings (GH component `NickName`, diagnostic error text, tree badges, layer names) via `innerHTML`. Always use `.textContent` / `createElementNS`.
- **Path-Traversal & Secret Hygiene in `GhSkillExporter`**: validate slugs strictly (`^[a-z0-9][a-z0-9-]{1,48}$`), reject `..`, root paths, drive letters, and symlinks outside `.miki-rhino/skills/`, and scrub any API-key/bearer-token patterns before writing files.
- **Zero `RhinoCommon`/`Grasshopper` references** outside `MikiRhino.Plugin`.

---

## 3. Exact Bridge & Component Contracts

### 3.1 Host Abstractions (`src/MikiRhino.Host.Abstractions/Bridge/GhWorkbenchContracts.cs` & `UiBridgeEnvelope.cs`)
Add typed requests (`UiToHostRequest`) and events (`HostToUiEvent`):
- **UI -> Host**:
  - `GhInspectWorkbenchRequest` (`"ghInspectWorkbench"`): `{ string? DocumentId, string? GhDocumentId }`
  - `GhDiagnoseNodeRequest` (`"ghDiagnoseNode"`): `{ string GhDocumentId, string NodeGuid }`
  - `GhBakeOutputsRequest` (`"ghBakeOutputs"`): `{ string GhDocumentId, string? TargetLayer, IReadOnlyList<string>? NodeGuids }`
  - `GhSaveAsSkillRequest` (`"ghSaveAsSkill"`): `{ string GhDocumentId, string Slug, string Name, string? NameZh, string Description }`
- **Host -> UI**:
  - `GhWorkbenchUpdatedEvent` (`"ghWorkbenchUpdated"`): `GhWorkbenchState`:
    - `bool Available`, `string? GhDocumentId`, `string? DocumentName`
    - `IReadOnlyList<GhWorkbenchStage> Stages` (`Id`, `Title`, `ColorHex`)
    - `IReadOnlyList<GhWorkbenchNode> Nodes` (`Guid`, `Name`, `NickName`, `StageId`, `X`, `Y`, `Health` `"ok"|"warning"|"error"`, `SolveTimeMs?`, `TreeBadges: string[]`, `DiagnosticMessage?`, `UpstreamGuids: string[]`)
    - `IReadOnlyList<GhWorkbenchWire> Wires` (`FromGuid`, `ToGuid`, `TreeModifier?`)
    - `IReadOnlyList<GhStageControlGroup> GroupedControls` (`StageId`, `StageTitle`, `Controls: ParameterControlItem[]`)
    - `GhWorkbenchMetrics? Metrics` (`double? GfaM2`, `double? WwrPct`, `double SolveTotalMs`, `int ErrorCount`, `int WarningCount`)
    - `IReadOnlyList<string> BakeTargetGuids`
  - `GhSkillSavedEvent` (`"ghSkillSaved"`): `{ bool Ok, string? Slug, string? SkillPath, string Message }`

### 3.2 Portable Skill Packaging Engine (`src/MikiRhino.Tools.Grasshopper/Engines/GhSkillExporter.cs`)
Pure `net8.0` engine:
- Validates `Slug` (`^[a-z0-9][a-z0-9-]{1,48}$`) and rejects reserved slugs (`builtin`, `examples`, `system`, `.`, `..`).
- Resolves target directory under `<projectRoot>/.miki-rhino/skills/<slug>/` verifying canonical `Path.GetFullPath` containment.
- Accepts validated `.ghx` bytes/string + `ParameterControlItem[]` metadata + bilingual (`en` & optional `zh-CN`) metadata, emits:
  - `<slug>.ghx`
  - `SKILL.md` with compliant YAML frontmatter (`id`, `name`, `name_zh`, `description`, `executionMode: grasshopper`, `ghx: <slug>.ghx`, `parameters: ...`) verified to parse cleanly with `MikiRhino.Skills.SkillParser`.

### 3.3 Host Adapter & Panel Wiring (`MikiRhinoPanel.GhWorkbench.cs`)
- Push `ghWorkbenchUpdated` automatically whenever `gh_build_graph`, `gh_patch_graph`, `gh_set_parameters`, or `ghInspectWorkbench` completes.
- `ghDiagnoseNode`: gathers the selected node's error/warning message, component name, upstream connected nodes + their `OutputTreeBadges`, and initiates a concise localized repair prompt turn in `ModelingSession` (calling `gh_patch_graph` / `gh_patch_script_component`).
- `ghBakeOutputs`: routes through `SafetyGate` (`DestructiveChange`) and invokes `gh_bake_outputs` inside `RhinoTransactionScope` (`UndoRecord`).
- `ghSaveAsSkill`: runs `GhSkillExporter`, triggers `reloadSkills` catalog refresh, and emits `ghSkillSaved`.

### 3.4 Frontend Workbench View (`ui/src/components/GhWorkbenchView.ts` & `HeaderBar.ts`)
- `HeaderBar.ts` adds a segmented tab bar: **`Chat`** | **`GH Workbench`** (showing red/amber error badge count when `metrics.errorCount + metrics.warningCount > 0`).
- `GhWorkbenchView.ts` renders:
  1. **Top Summary Strip**: active GH document name, Refresh button, live metrics pills (`Solve ms`, `GFA`, `WWR`, `Errors/Warnings`).
  2. **Empty State** (when `!available`): explains how to start or open a GH graph, with **"Refresh"** and **"Start Parametric Form-Finding"** button (switches to `Chat`, activates `ParametricMode = true`, focuses prompt).
  3. **Interactive SVG Stage Pipeline / Node Graph**:
     - Renders horizontal stage columns with `<g>` stage header pills, node rects/chips positioned from `X/Y` (or stage-grouped layout fallback), cubic Bezier `<path>` wires (highlighting `Graft`/`Flatten` badges), Data Tree badge chips (`{0;0} × 24`), and slow-node pill (`>= 50ms`).
     - Clicking any node selects it and opens the **Node Diagnostic Drawer** below the SVG; if `health !== 'ok'`, displays error text, upstream node names, and **"Diagnose & Auto-Fix"** button.
  4. **HDA Grouped Parameter Control Deck**:
     - Collapsible/scrollable stage cards containing sliders (reusing `InlineSliderCard` range/debounced preview semantics) + **"Apply Changes"** (`commit: true`) + **"Bake to Layer"** bar (optional target layer input) + **"Save as Miki Skill"** inline popover (slug, name, description -> submits `ghSaveAsSkill` and shows inline feedback).
- Full `en.ts` and `zh-CN.ts` coverage (100% key parity).

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Tools.Grasshopper.Tests/GhSkillExporterTests.cs`:
   - Rejects invalid slugs (`../escape`, `UPPER`, empty, `a`, `CON`), rejects symlink/path escape outside `.miki-rhino/skills/`, strips secret-like tokens if accidentally passed in descriptions, and produces a `.ghx` + `SKILL.md` bundle that `SkillParser` loads cleanly.
2. `tests/MikiRhino.Host.Tests/GhWorkbenchBridgeTests.cs`:
   - `UiBridgeCodec` round-trips `GhInspectWorkbenchRequest`, `GhDiagnoseNodeRequest`, `GhBakeOutputsRequest`, `GhSaveAsSkillRequest`, `GhWorkbenchUpdatedEvent`, and `GhSkillSavedEvent`.
   - Rejects malformed slugs/GUIDs cleanly at codec boundary.
3. `ui/tests/ghWorkbench.test.ts` & `i18n.test.ts`:
   - Tab switching `Chat` <-> `GH Workbench` in `store` and `HeaderBar`.
   - SVG node pipeline renders stages/nodes/health classes without raw HTML injection (tests malicious `<img onerror=...>` nickname renders as inert text).
   - Clicking an error node dispatches `ghDiagnoseNode`; Bake dispatches `ghBakeOutputs`; Save Skill validates slug & dispatches `ghSaveAsSkill`.
   - 100% `en`/`zh-CN` key parity.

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
