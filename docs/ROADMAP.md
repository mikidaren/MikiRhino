# MikiRhino Product Roadmap

**Vision**: Build the global open-core standard for AI-native CAD & BIM collaboration in Rhino and Grasshopper — combining commercial-grade UX (parity with Reer AI) with BYOK sovereignty, deterministic geometry verification, and an open Miki Skills ecosystem.

---

## Commercialization & Open-Core Boundary

- **Open Source (MIT)**: Core Rhino plugin, In-Process CAD Host, Multi-Provider BYOK router, Miki Skills runtime, built-in productivity skills (`/sync`, `/drawing`, `/audit`), and core OpenBIM verification.
- **Future Commercial Pro Tier (Optional, Never Locks Core)**: Specialized firm-grade BIM/code-compliance skill packs, team skill-registry sync, and enterprise deployment/support.

---

## Milestones

### Milestone 0 — Clean Foundation & Cloud-Verified Core (Sprint 1 — Completed)
- [x] Initialize `mikidaren/MikiRhino` with `AGENTS.md`, `ARCHITECTURE.md`, and offline `legacy-invariants.md`.
- [x] **S1-01**: Solution scaffold, `MikiRhino.Core` (`ISecretStore`, endpoint security) & `MikiRhino.Providers` (OpenAI, Anthropic + Prompt Cache, Gemini, Magpie preset) — `PR #6` (127 tests).
- [x] **S1-02**: `MikiRhino.Agent` (`ModelingSession`, `ProjectWorkflow`, `ModelingContextProjection`, `ModelingRunMeter`, `SafetyGate`) — `PR #8` (75 tests).
- [x] **S1-03**: `MikiRhino.Skills` open `SKILL.md` engine + initial built-in skills (`/sync`, `/drawing`, `/audit`) — `PR #9` (97 tests).
- [x] **S1-04**: Modular Vite + TypeScript single-file embedded panel UI with full `en` / `zh-CN` i18n, slash-command palette, diff inspector, and token meter — `PR #7` (50 Vitest tests).
- [x] **S1-05**: `MikiRhino.Host.Abstractions` & `MikiRhino.Plugin` (Rhino 8 & Rhino 9 dual-target In-Process Tool Host via `RhinoTarget=rh8|rh9`, atomic `UndoRecord`, `DisplayConduit` preview scaffold) — `PR #10` (61 host tests; 360/360 .NET + 50/50 Vitest green on Ubuntu & Windows).

**Exit Gate**: Passed in CI and local Windows verification (`rh8` & `rh9` Release builds, 0 warnings, 360 .NET + 50 Vitest tests passing). Live Rhino 8/9 host smoke test moves into Milestone 1.

### Milestone 1 — Rhino 8 & 9 Production Reliability (Sprint 2 Wave 1: `S2-01` — Code Complete)
- [x] **S2-01**: Non-modal docked preview UX (remove modal dialog lock so viewport orbit/zoom stays live), Rhino 8.21+ / 9.0 NuGet alignment, Python skill execution bridge, and `scripts/build-yak.ps1` + `scripts/install-local.ps1` — `PR #15`.
- [ ] Live Windows integration testing in both **Rhino 8 (8.20+)** and **Rhino 9** (selection, layer audits, exact NURBS/Brep creation, viewport capture, `DisplayConduit` diff highlighting).
- [ ] Single-turn atomic `Ctrl+Z` verification across multi-tool edits in Rhino 8 and Rhino 9.
- [ ] macOS `ISecretStore` (Keychain) and Eto WebView verification prep.

**Exit Gate**: Same codebase produces validated `.yak` packages verified live on both Rhino 8 and Rhino 9 Windows with zero regressions.

### Milestone 2 — Reer AI Functional Parity (Sprint 2 Wave 2: `S2-02` – `S2-04` — Code Complete)
- [x] **S2-02 (`/sync`)**: Batch layer normalization, duplicate block consolidation, naming rules, GFA & window-to-wall ratio (WWR) calculations with viewport violation highlighting (`MikiRhino.Tools.Sync`) — `PR #17`.
- [x] **S2-03 (`/drawing`)**: Automated `ClippingPlane` / section generation, `Make2D` layer sorting, line weights/fills, `Layout` + `DetailView` composition, and vector PDF export (`MikiRhino.Tools.Drawing`) — `PR #16`.
- [x] **S2-04 (`/grasshopper`)**: Inspect `.ghx` / active `.gh` definitions, read component errors, adjust sliders/panels safely, patch script components, and bind GH-as-Skill workflows (`MikiRhino.Tools.Grasshopper`) — `PR #18`.
- [ ] **Miki Skills Community Pack**: Hot-reload project `.miki-rhino/skills/` and user skills; publish starter skill templates.

**Exit Gate**: All Sprint 2 domain engines & adapters pass 627 .NET + 50 Vitest unit tests (`0` warnings) on `main`; live Rhino 8/9 host demos queued for UAT alongside Milestone 3.

### Milestone 3 — Differentiation & Global Launch (Sprint 3: `S3-01` – `S3-04` — Code Complete)
- [x] **S3-01 (`/openbim` Generalized Spatial Reviewer)**: Multi-storey polygonal OpenBIM project engine + deterministic circulation/opening/clash reviewer (`MikiRhino.OpenBim`) — `PR #24`.
- [x] **S3-02 (Compliant Optional IFC4 Add-on)**: On-demand external OCC-only (non-GPL) offline runtime with SHA-256 provenance validation & readback verification (`MikiRhino.Tools.Ifc`) — `PR #25`.
- [x] **S3-03 (Project Context & `/render`)**: Cross-file `.3dm` project manifest (`File3dm.Read`) + viewport display presets & batch captures (`MikiRhino.Tools.Project`) — `PR #23`.
- [x] **S3-04 (Benchmarks & Global Release Kit)**: 6-case reproducible AEC benchmark CLI (`MikiRhino.Benchmarks`), `QUICKSTART.md`, `FOOD4RHINO.md`, and `verify-release.ps1` — `PR #26` (`792` .NET + `50` Vitest tests green, `6/6` offline-replay passing).

### Milestone 4 — Commercial Polish, MCP Interop & Live Rhino 8/9 Launch (Sprint 4: `S4-01` – `S4-04` — Code Complete)
- [x] **S4-01 (Win PS 5.1 & macOS Keychain)**: Stock Windows PowerShell 5.1 compatibility for all scripts + `MacOsKeychainSecretStore` & `SecretStoreFactory` — `PR #31`.
- [x] **S4-02 (Built-in Standard MCP Server)**: Loopback-only Streamable HTTP MCP hub (`MikiRhino.McpServer`) with Bearer token auth & `SafetyGate` enforcement — `PR #33`.
- [x] **S4-03 (Commercial Panel UI)**: XSS-safe Markdown tables & code copy, viewport lightbox, Skills Explorer drawer, 1-click Undo Last Turn, and sanitized per-doc session history — `PR #34`.
- [x] **S4-04 (`MikiRhinoSelfTest` Hardware UAT)**: Built-in non-destructive 7-step Rhino 8.20+/9 live self-test command — `PR #32` (`887` .NET + `83` Vitest + `89` PS 5.1 packaging checks + real `rh8` & `rh9` `.yak` packages built!).

### Milestone 5 — Live Rhino 8/9 Hardware UAT & v0.2.0 Public Launch (Sprint 5: `S5-01` – `S5-02`)
- [x] **S5-01 (Automated Release Pipeline & Flagship Docs)**: `.github/workflows/release.yml` on `v*` tags + flagship `README.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md` — `PR #37`.
- [x] **S5-02 (Community Example Skills & Live BYOK Bench)**: 3 architectural example skills (`prompt` / `python` / `grasshopper`) + `--live` BYOK benchmark mode for head-to-head **MikiRhino vs. Reer AI** evaluation — `PR #38` (`942` .NET + `83` Vitest + `89` PS 5.1 packaging checks + `6/6` offline benchmarks).
- [ ] **Live Hardware UAT**: Automated Rhino 8.30 & Rhino 9.0 UAT (`MikiRhinoSelfTest` **2/2 PASS**, `documentUnchanged=true`, + 4/4 `skills/parametric/*.ghx` **8/8 PASS**) verified on `1dd809b`; final Sprint 8 smoke + GUI walkthrough -> tag public release -> publish to Yak & Food4Rhino -> archive legacy `Miki-Rhino` & `Magpie-Rhino`.

### Milestone 6 — v1.0 Spatial UX & Global OSM Site Context (Sprint 6 — Code Complete, see [`PRD-v1.0.md`](PRD-v1.0.md))
- [x] **S6-01 (Live Selection & 3D Spatial HUD)**: Debounced viewport selection chip + `DisplayConduit` 3D screen-space metric/alert HUD callouts (`/sync` WWR & `/openbim` failures) — `PR #42`.
- [x] **S6-02 (`/site` Global OSM & Urban Context Engine)**: Overpass / `.osm` / `.geojson` -> local metric `(0,0,0)` native Extrusions + `UserText` + context FAR & buildable setback envelope (`MikiRhino.Tools.Site`) — `PR #43`.
- [x] **S6-03 (Visual Sketch-to-Edit & Inline Sliders)**: Interactive HTML5 `<canvas>` viewport redline markup attached to multimodal prompts + live inline parameter sliders in chat — `PR #44`.

### Milestone 7 — v1.0 Parametric-First Modeling, GH Workbench & Design Options (Sprint 7 — Code Complete, see [`PRD-v1.0.md`](PRD-v1.0.md))
- [x] **S7-01 (Parametric Graph IR, Auto-Layout Compiler & Parametric-First Mode)**: Typed `GhGraphRecipe` IR, static port/Data-Tree validator, Sugiyama left-to-right auto-layout with color-coded `GH_Group` stages, `.ghx` & live canvas compiler (`gh_build_graph`, `gh_patch_graph`, `gh_bake_outputs`), enriched graph telemetry, and Composer `Parametric Mode` toggle — `PR #48`, [`specs/S7-01-parametric-graph-ir-and-auto-layout.md`](specs/S7-01-parametric-graph-ir-and-auto-layout.md).
- [x] **S7-02 (Visual GH Workbench UI & Click-to-Heal)**: Switchable **Chat | GH Workbench** panel tab (pure lightweight SVG), live stage pipeline / mini node map (OK/Warning/Error + Data Tree badges + solve ms), click-to-heal node auto-fix, HDA-style grouped Parameter Control Deck synced with 3D Spatial HUD, 1-click Bake to Layer, and 1-click Save as Miki Skill — `PR #49`, [`specs/S7-02-visual-gh-workbench-ui.md`](specs/S7-02-visual-gh-workbench-ui.md).
- [x] **S7-03 (A/B/C Design Option Explorer & Parametric Form-Finding Templates)**: Multi-option side-by-side comparison cards (thumbnails + GFA/WWR/OpenBIM metric matrix + 1-click viewport preview switching + atomic Commit/Discard) and 4 validated architectural parametric templates (`skills/parametric/`: twisted tower, solar courtyard, waffle canopy, adaptive facade) — `PR #50`, [`specs/S7-03-design-options-and-parametric-templates.md`](specs/S7-03-design-options-and-parametric-templates.md).

### Milestone 8 — v1.0 Hardcore AEC Productivity: Industrial GH, Environmental Goal-Seek & Pro Drawing (Sprint 8 — Code Complete, see [`PRD-v1.0.md`](PRD-v1.0.md))
- [x] **S8-01 (Industrial GH Catalog, Binary `.gh` Support & Messy-Canvas Auto-Tidy/Explain)**: Expand `GhComponentCatalog` to 104 verified Rhino 8/9 native Grasshopper components, add pure `net8.0` binary `.gh` archive inspection alongside `.ghx`, and ship `gh_tidy_and_explain` + 1-click **"Auto-Tidy & Explain"** in GH Workbench (semantic stage grouping, auto-renaming generic sliders, non-overlapping Sugiyama re-layout, bilingual logic guide) — `PR #56`, [`specs/S8-01-industrial-gh-catalog-and-canvas-tidy.md`](specs/S8-01-industrial-gh-catalog-and-canvas-tidy.md).
- [x] **S8-02 (Pure-RhinoCommon Solar/View Analysis & Metric Goal-Seek Optimizer)**: New pure `net8.0` `MikiRhino.Tools.Analysis` + Rhino ray-casting adapter (`analysis_solar_hours`, `analysis_view_quality`, 3D Spatial HUD/mesh heatmap visualization) and `parametric_goal_seek` constrained solver feeding compliant A/B/C options directly into `DesignOptionStore` + `/analyze` built-in skill — `PR #54`, [`specs/S8-02-environmental-analysis-and-goal-seek.md`](specs/S8-02-environmental-analysis-and-goal-seek.md).
- [x] **S8-03 (Pro `/drawing` Documentation, Provider Onboarding Presets & Design Constraints Pinboard)**: Section cut poche hatch fills, orthogonal baseline dimension chains, elevation markers, configurable A3/A1/ArchD titleblocks, 1-click provider presets + connection test in `SettingsModal`, per-document persistent Design Constraints Pinboard injected into `ModelingSession`, and Yak packaging verification — `PR #55`, [`specs/S8-03-pro-drawing-onboarding-and-constraints.md`](specs/S8-03-pro-drawing-onboarding-and-constraints.md).

### Milestone 9 — v1.0 Magpie Ecosystem Bridge, Apple Liquid Glass UI & Pluggable AEC Toolkit (Sprint 9 — Code Complete, see [`PRD-v1.0.md`](PRD-v1.0.md))
- [x] **S9-01 (Magpie Bidirectional Auto-Handshake & Marketplace Bridge Contract)**: User-ACL local MCP discovery descriptor (`mcp-bridge.json`), optional auto-start MCP bridge on Rhino launch, first-class `MagpieGateway` 1-click preset & live gateway probe, and clean bridge contract (`docs/architecture/MAGPIE-BRIDGE.md`) to refactor `mikidaren/Magpie-Rhino` into a thin Magpie Marketplace connector pointing directly to MikiRhino — `PR #61`, [`specs/S9-01-magpie-bidirectional-handshake-bridge.md`](specs/S9-01-magpie-bidirectional-handshake-bridge.md).
- [x] **S9-02 (Apple Liquid Glass UI & Tri-Mode Adaptive Theme)**: Full Apple Liquid Glass design system (`Light Frost` / `Dark Glass` / `System` default), multi-layer frosted refraction (`backdrop-filter`), specular hairline highlights, floating pill segmented controls & tactile sliders, WCAG AA contrast, reduced-transparency/motion fallbacks, and gzip `< 70 KB` — `PR #60`, [`specs/S9-02-apple-liquid-glass-ui.md`](specs/S9-02-apple-liquid-glass-ui.md).
- [x] **S9-03 (Pluggable Skill Engine `find_skills`/`activate_skill` & 4 Built-in AEC Toolkit Packs)**: Progressive tool disclosure (`find_skills` weighted bilingual search + `activate_skill` dynamic tool mounting), plug/unplug toggles in `SkillsDrawer`, and pure `net8.0` `MikiRhino.Tools.Toolkit` + 4 pluggable skill packs (`panelize`, `diagram`, `cad-clean`, `terrain`) — `PR #62`, [`specs/S9-03-pluggable-skills-and-aec-toolkit.md`](specs/S9-03-pluggable-skills-and-aec-toolkit.md).

### Milestone 10 — Optional Visual AI Rendering (Post-v1.0 Backlog — Deprioritized by Product Owner)
- [ ] **S10-01 (`/render` Dual-Mode AI Rendering)**: BYOK AI architectural image rendering (Gemini Image / OpenAI Image / local ComfyUI) from viewport depth/clay/line captures + interactive before/after split slider.


### Sprint 11 — Native production workflow baseline
- [x] S11-01: default YOLO, GH revision and schema fixes, OSM fallbacks (PR #72).
- [ ] S11-02: native PBR, named cameras, OSM road surfaces and high-detail twisted tower. Existing development branch; do not duplicate. Inspected head `9b61a0e` is not integrated at the baseline of this roadmap update.

### Milestone 11 — AI-Native Design Studio (Sprints 12–14; planned, implementation pending)
Core principle: AI creates design logic; parametric engines generate geometry; deterministic engines verify results; architects retain final design authority.
- [ ] **S12-01** — Dynamic GH component registry ([#73](https://github.com/mikidaren/MikiRhino/issues/73); [draft PR #82](https://github.com/mikidaren/MikiRhino/pull/82)).
- [ ] **S12-02** — Protected incremental GH editing ([#74](https://github.com/mikidaren/MikiRhino/issues/74); [draft PR #81](https://github.com/mikidaren/MikiRhino/pull/81)).
- [ ] **S13-01** — Persistent Miki LiveModel ([#75](https://github.com/mikidaren/MikiRhino/issues/75); [draft PR #80](https://github.com/mikidaren/MikiRhino/pull/80)).
- [ ] **S14-01** — Local-first Miki Project Brain ([#76](https://github.com/mikidaren/MikiRhino/issues/76); [draft PR #79](https://github.com/mikidaren/MikiRhino/pull/79)).
- [ ] **S14-02** — Open Miki Skills Studio ([#77](https://github.com/mikidaren/MikiRhino/issues/77); [draft PR #78](https://github.com/mikidaren/MikiRhino/pull/78)).

Sequence: S11-02 owner integration precedes shared GH recipe/validator/bake modifications. S12-01 and S12-02 coordinate shared files; S13-01 depends on S12-02 and S11-02, with S12-01 for dynamic components. S14-01 can proceed independently; full S14-02 depends on S13-01, S14-01 and S12-01. Initial draft branches contain specifications only; rebase or explicitly stack on prerequisites before implementation. No automatic merges.

Exit gate: five flagship case workflows, dual Rhino 8.30/9 UAT, existing Ubuntu and Windows CI, zero build warnings/errors, UI gzip <70 KB, packaging, no mandatory new dependency and no Python workaround. See [benchmark acceptance plan](reference/S12-14-AEC-ACCEPTANCE.md).

### Milestone 12 — Advanced architectural design workspace (Sprints 15–19; backlog only)
| Sprint | Planned capability | Product mechanism reference |
|---|---|---|
| 15 | Architectural floor plans, unit library and site capacity | Finch, TestFit |
| 16 | Pareto multi-objective search and real-time building performance | Wallacei, Autodesk Forma |
| 17 | Design versions, object-level diffs, branching and restoration | Speckle |
| 18 | Optional RhinoAI interoperability, GH2 and macOS | McNeel RhinoAI |
| 19 | Open skills community and optional team collaboration | Reer |
Do not implement this backlog during Sprints 12–14. See [RhinoAI source audit](reference/RHINOAI-INTEROP-AUDIT-20261204.md) and [S18-01 candidate spec](specs/S18-01-rhinoai-optional-interop-candidate.md). No new mandatory runtime coupling.
