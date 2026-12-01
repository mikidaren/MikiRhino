# Spec S9-03: Pluggable Skill Engine (`find_skills` / `activate_skill`) & 4 Built-in AEC Toolkit Packs

**Status**: Ready to Execute (Sprint 9 — Wave 1, parallel with `S9-01` & `S9-02`)  
**Branch**: `feat/s9-03-pluggable-skills-and-aec-toolkit` (base: `main`)  
**Dependencies**: Merged Sprint 8  
**Target PR Scope**:
- `MikiRhino.sln` (register `src/MikiRhino.Tools.Toolkit` & `tests/MikiRhino.Tools.Toolkit.Tests`)
- `src/MikiRhino.Core/Configuration/WorkspaceSettings.cs` (additive `IReadOnlyList<string> DisabledSkillIds`)
- `src/MikiRhino.Skills/` (`Model/SkillDefinition.cs`, `Loading/SkillFrontmatterParser.cs`, `Loading/SkillLoader.cs`, `Catalog/SkillSearchEngine.cs` [new], `Catalog/SkillCatalog.cs`)
- `src/MikiRhino.Agent/` (`Session/SkillActivationRegistry.cs` [new], `Session/ModelingSession.cs`, `Workflow/ModelingRunOptions.cs`, `Localization/AgentI18n.cs`)
- `src/MikiRhino.Host.Abstractions/Bridge/` (`SkillToggleContracts.cs` [new], additive `UiBridgeEnvelope.cs`)
- `src/MikiRhino.Tools.Toolkit/` (pure `net8.0`, ZERO `RhinoCommon` refs: `MikiRhino.Tools.Toolkit.csproj`, `Models/ToolkitModels.cs`, `Engines/SurfacePanelizationEngine.cs`, `Engines/ExplodedAxonEngine.cs`, `Engines/CadCleanupAndBomEngine.cs`, `Engines/TerrainAndLaserSliceEngine.cs`, `ToolkitToolDefinitions.cs`, `Localization/ToolkitI18n.cs`)
- `src/MikiRhino.Plugin/` (`MikiRhino.Plugin.csproj`, `Host/ToolkitToolsAdapter.cs` [new], `Host/InProcessCadTools.cs` [additive], `UI/MikiRhinoPanel.SkillToggles.cs` [new], `UI/MikiRhinoPanel.cs` [additive])
- `skills/packs/` (`panelize/SKILL.md`, `diagram/SKILL.md`, `cad-clean/SKILL.md`, `terrain/SKILL.md`) + `scripts/build-yak.ps1` & `scripts/test-packaging.ps1`
- `ui/` (`src/components/SkillsDrawer.ts`, `src/bridge/protocol.ts`, `src/bridge/hostBridge.ts`, `src/state/store.ts`, `src/styles/theme.css`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/pluggableSkills.test.ts`)
- `tests/MikiRhino.Tools.Toolkit.Tests/`, `tests/MikiRhino.Skills.Tests/`, `tests/MikiRhino.Agent.Tests/`

---

## 1. Objective

Solve the dual architectural challenge of adding powerhouse built-in Rhino utilities ("things Rhino lacks out-of-the-box that architects install plugins for") **without bloating per-turn LLM tool prompts**:
1. **Pluggable Skill Architecture + Progressive Disclosure (`find_skills` / `activate_skill`)**:
   - Users can plug/unplug (`enable` / `disable`) individual Skill Packs right inside `SkillsDrawer.ts` (persisted via `WorkspaceSettings.DisabledSkillIds`);
   - AI gets lightweight always-on meta-tools (`find_skills` + `activate_skill`) so instead of dumping 60+ tool schemas into every turn, the agent discovers the exact AEC Skill Pack on demand (matching both English & Chinese tags/queries) and mounts its native C# tools only when needed!
2. **4 Deterministic Native C# AEC Utility Packs (`MikiRhino.Tools.Toolkit` + `skills/packs/`)**:
   - **`/panelize`** (LunchBox / PanelingTools alternative): Quad / Diagrid / Hexagonal / Staggered / SpaceTruss facade panelization + mullions + **planarity deviation audit with 3D Spatial HUD warnings**;
   - **`/diagram`** (Exploded Axon & Presentation Views): level/layer/category Z or triaxial **exploded axonometric diagrams** with leader dashed lines, live preview/restore or atomic commit + Isometric/Military/Dimetric camera presets;
   - **`/cad-clean`** (EleFront / DWG Cleanup & BOM): **flatten to Z=0 + deduplicate collinear/overlapping curves + tolerance-based polyline auto-close**, auto-convert identical geometry into shared Rhino `Block` instances, and export formula-injection-safe **CSV/JSON BOM**;
   - **`/terrain`** (Delaunay Terrain & Laser-Cut Physical Model Slicer): zero-GPL 2D Bowyer-Watson Delaunay mesh from contours/points + scaled physical model contour slicing (`1:500`, board thickness `2mm/3mm`) with engraved labels & 2D sheet nesting.

---

## 2. Out of Scope & Architectural Redlines

- **Zero `RhinoCommon` / `Grasshopper` references** inside `MikiRhino.Tools.Toolkit`, `MikiRhino.Skills`, or `MikiRhino.Agent`.
- **Zero GPL/AGPL dependencies** (implement pure C# Bowyer-Watson Delaunay triangulation inside `MikiRhino.Tools.Toolkit`; zero external mesh libs).
- **CSV Formula Injection Neutralization**: `CadCleanupAndBomEngine` MUST neutralize cell values starting with `=`, `+`, `-`, `@`, `\t`, or `\r` (e.g., prefix `'`) and RFC-4180 quote strings before exporting CSV BOM files inside workspace.
- **SafetyGate + Atomic Undo**: all mutating toolkit operations (`toolkit_panelize_surface` when `commit: true`, `toolkit_exploded_axon` when `commit: true`, `toolkit_clean_cad_curves`, `toolkit_deduplicate_blocks`, `toolkit_build_terrain_mesh`, `toolkit_slice_laser_contours` when writing Rhino geometry) MUST run inside `RhinoTransactionScope` behind `SafetyGate`.
- **Backwards Compatibility**: existing `ModelingSession` runs with `ProgressiveSkillDiscovery = false` (default when no skill registry is attached) MUST continue passing 100% unchanged!
- **Minimal Conflict Discipline**: Keep new host/bridge files isolated (`SkillToggleContracts.cs`, `MikiRhinoPanel.SkillToggles.cs`, `ToolkitToolsAdapter.cs`); keep shared edits (`WorkspaceSettings.cs`, `UiBridgeEnvelope.cs`, `MikiRhinoPanel.cs`, `InProcessCadTools.cs`, `protocol.ts`, `hostBridge.ts`, `store.ts`, `en.ts`, `zh-CN.ts`) cleanly additive.

---

## 3. Exact Specifications

### 3.1 Pluggable Skill Metadata, Search & Toggles
- **`SkillDefinition` (`MikiRhino.Skills`)**:
  - Add optional properties (with safe defaults): `string Category = "general"`, `IReadOnlyList<string> Tools = []`, `bool AlwaysOn = false`.
  - Parse `category`, `tools` (YAML list of tool names), and `always_on` in `SkillFrontmatterParser.cs`.
  - Update `SkillLoader` to scan `skills/packs/` (built-in pluggable AEC packs) cleanly alongside `skills/builtin/` and `skills/parametric/`.
- **`SkillSearchEngine.cs`**:
  - Deterministic weighted bilingual search over **enabled** skills (`Id`, `SlashCommand`, `Name`, `NameZh`, `Category`, `Tags`, `Description`, `DescriptionZh`), supporting multi-token English & CJK substring matching and optional category filter.
- **Bridge & `SkillsDrawer.ts`**:
  - `BridgeSkillMetadata` adds optional `string Category = "general"`, `bool Enabled = true`, `bool AlwaysOn = false`.
  - UI -> Host: `SetSkillEnabledRequest` (`"setSkillEnabled"`): `{ string SkillId, bool Enabled }` -> updates `WorkspaceSettings.DisabledSkillIds`, saves settings, and re-emits updated skill list (`SkillsUpdatedEvent` or hydrated skills refresh).
  - `SkillsDrawer.ts`: shows category filter/pills + a clean toggle switch on each skill item (disabled for `AlwaysOn` core skills like `/audit` if pinned, toggleable for all pack/user skills) without losing the 1-click `/command` insertion flow.

### 3.2 `ModelingSession` Progressive Skill Discovery (`find_skills` / `activate_skill`)
- Add `SkillActivationRegistry` + `ModelingRunOptions.ProgressiveSkillDiscovery` (`bool`, default `false` unless caller supplies a `SkillCatalog` + opts in; `MikiRhinoPanel` enables it cleanly with core CAD tools + `AlwaysOn` skills always mounted!).
- Built-in meta-tools injected when progressive discovery is active:
  1. `find_skills` (`ReadOnly: true`): `{ query: string, category?: string, limit?: int }` -> searches enabled skills via `SkillSearchEngine` and returns top matches (`id`, `slashCommand`, `name`, `description`, `tools`, `isActive`).
  2. `activate_skill` (`ReadOnly: true`): `{ skillId: string }` -> activates the enabled skill in `SkillActivationRegistry`, returns its `SKILL.md` operational guidance + unlocked tool names so subsequent loop iterations in `ModelingSession` dynamically include those tools' descriptors!
- Guardrail: disabled skills CANNOT be activated or invoked even if the model guesses their name.

### 3.3 `MikiRhino.Tools.Toolkit` Pure `net8.0` Engines + `ToolkitToolsAdapter.cs`
1. **`SurfacePanelizationEngine.cs`** (`toolkit_panelize_surface`, `toolkit_audit_panel_planarity`):
   - Generates `Quad`, `Diagrid`, `Hexagonal`, `Staggered`, and `SpaceTruss` panel vertex grids & optional mullion frame offsets over UV grid (`UCount`, `VCount` `1..80`, max `4000` panels).
   - Calculates exact planar deviation (diagonal / best-fit plane distance in mm) per quad/polygon panel -> flags deviations `> maxDeviationMm` (`default 5.0 mm`), returns summary (`TotalPanels`, `FlatPanels`, `WarpedPanels`, `MaxDeviationMm`) + 3D `HudCallout` markers!
2. **`ExplodedAxonEngine.cs`** (`toolkit_exploded_axon`, `toolkit_set_axon_camera`):
   - Computes explosion displacements grouped by `LevelZ` (elevation bucket tolerance), `Layer`, or `Category`, along `VerticalZ` or `Triaxial`, plus leader line endpoints (`StartM`, `EndM`). Supports `previewOnly` conduit preview vs. atomic commit.
   - Computes standard axonometric parallel-projection camera eye/target/up vectors (`Isometric`, `Military`, `Dimetric`, `Northeast`/`Southeast`/`Southwest`/`Northwest`).
3. **`CadCleanupAndBomEngine.cs`** (`toolkit_clean_cad_curves`, `toolkit_deduplicate_blocks`, `toolkit_export_bom`):
   - Clean 2D curves: projects vertices to `Z = 0`, deduplicates collinear/overlapping segments (`toleranceM`), snaps & closes near-closed open polylines (`gap <= closeToleranceM`), returning cleaned geometries + deterministic change counts.
   - Deduplicate blocks: groups parts by canonical geometric signature (`ShapeSignature` quantized to tolerance) and builds Rhino Block grouping plan.
   - Export BOM: produces aggregate schedule rows (`Key`, `Category`, `Layer`, `Level`, `Material`, `Count`, `LengthM`, `AreaM2`, `VolumeM3`) serialized to RFC-4180 CSV (formula-neutralized!) or JSON inside a verified workspace path.
4. **`TerrainAndLaserSliceEngine.cs`** (`toolkit_build_terrain_mesh`, `toolkit_slice_laser_contours`):
   - Deterministic 2D Bowyer-Watson Delaunay triangulation from `(X, Y, Z)` points (capped `<= 10,000` points) producing clean non-degenerate triangle index triples + area/slope diagnostics -> `ToolkitToolsAdapter` constructs native `Rhino.Geometry.Mesh`.
   - Laser slicer: takes elevation range, scale denominator (e.g., `500`), board thickness mm (`1.0..10.0`), sheet `(WidthMm, HeightMm)`, computes exact cut elevations in model units, assigns engraved sheet IDs (`L01`, `L02`, ...), and computes shelf-packed non-overlapping 2D nesting offsets per sheet!

### 3.4 4 Built-in Pluggable Skill Packs (`skills/packs/`)
Author bilingual (`en` & `zh-CN`) `SKILL.md` files declaring `category`, `tools`, `tags`, and clear operational guidance:
- `skills/packs/panelize/SKILL.md` (`/panelize`)
- `skills/packs/diagram/SKILL.md` (`/diagram`)
- `skills/packs/cad-clean/SKILL.md` (`/cad-clean`)
- `skills/packs/terrain/SKILL.md` (`/terrain`)
Ensure `scripts/build-yak.ps1` and `scripts/test-packaging.ps1` copy and verify `skills/packs/` inside the `.yak` bundle cleanly!

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Tools.Toolkit.Tests/`:
   - `SurfacePanelizationEngineTests`: verifies Quad/Diagrid/Hex/Staggered/SpaceTruss vertex counts, frame offsets, and planar vs. twisted-quad deviation detection (`mm`).
   - `ExplodedAxonEngineTests`: verifies monotonic Z-tier displacement ordering, leader vectors, and Isometric/Military camera vectors.
   - `CadCleanupAndBomEngineTests`: verifies Z=0 flattening, collinear duplicate removal, open-gap closing, canonical Block signature grouping, and CSV formula-injection neutralization (`=CMD()` -> `'=CMD()`).
   - `TerrainAndLaserSliceEngineTests`: verifies Bowyer-Watson Delaunay valid winding & zero flipped triangles on hills/grid contours, point-cap enforcement, and laser-cut non-overlapping 2D sheet nesting.
2. `tests/MikiRhino.Skills.Tests/` & `tests/MikiRhino.Agent.Tests/`:
   - Tests scanning `skills/packs/*`, disabling/enabling skills via `DisabledSkillIds`, `SkillSearchEngine` weighted bilingual ranking, and `ModelingSession` calling `find_skills` -> `activate_skill` -> dynamically unlocking tool execution in the next turn (and rejecting disabled skills).
3. `tests/MikiRhino.Host.Tests/` & `ui/tests/pluggableSkills.test.ts`:
   - `UiBridgeCodec` round-trips `SetSkillEnabledRequest` & updated `BridgeSkillMetadata`; `SkillsDrawer` toggles skill state cleanly; `100%` `en`/`zh-CN` key parity.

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
Zero warnings, zero errors on `rh8` & `rh9`, Ubuntu + Windows CI green, packaging checks green, single-file UI gzip `< 200 KB`.
