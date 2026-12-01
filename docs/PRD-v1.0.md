# MikiRhino v1.0 Product Requirements Document (PRD)

**Product**: MikiRhino — The Open Spatial AI Copilot for Rhino 8.20+ & Rhino 9  
**Document Version**: 1.3  
**Status**: Approved for Sprint 6–8 (Complete) & Sprint 9 Execution (AI Rendering deferred to Backlog)  
**License Model**: MIT Open Core (BYOK + Open Miki Skills + Built-in Loopback MCP)

---

## 1. Product Vision & Strategic Positioning

MikiRhino v0.2.0 established an audited, rock-solid engineering core: 100% in-process `RhinoCommon` execution (no fragile `RhinoAI` reflection or `_MCPStart`), Rhino 8.20+ & 9.0 Windows dual-target `.yak` packaging, multi-provider BYOK routing, deterministic `/sync`, `/drawing`, `/grasshopper`, `/openbim`, `/render`, optional compliant IFC4, and a built-in loopback MCP server.

**MikiRhino v1.0** bridges the remaining experiential gap between "a strong CAD engineering plugin" and **"the spatial AI design workspace architects fall in love with on sight"**—surpassing commercial closed SaaS rivals like **Reer AI** across four pillars:
1. **Zero-Friction Spatial Awareness**: Live viewport selection sync, 3D HUD metric callouts directly inside the Rhino viewport, and sketch-to-edit redline markup over viewport captures.
2. **Global Site & Urban Intelligence (`/site`)**: One-prompt OpenStreetMap / GeoJSON / Overpass import projected cleanly into local metric coordinates `(0,0,0)` with semantic Rhino layers, building `UserText`, and instant setback/FAR analysis.
3. **Human-in-the-Loop Interactive Controls**: Live inline parameter sliders in chat, A/B/C multi-option comparison cards, and visual diff previews—eliminating tedious back-and-forth typing.
4. **Compelling Presentation Outputs**: Dual-mode `/render` (native viewport captures + BYOK AI architectural rendering via Gemini / OpenAI / local ComfyUI) and `/drawing` pro documentation (poche fills, dimension chains, titleblocks).

---

## 2. Target Personas & Core Jobs-to-be-Done (JTBD)

| Persona | Core Pain Point Today | MikiRhino v1.0 Solution |
|---|---|---|
| **Urban & Site Designer** | Downloading `.osm` files manually, paying for CADMapper, fixing broken units/coordinates in Grasshopper | `/site`: Fetch OSM/GeoJSON into exact metric Rhino Extrusions + layers + instant context FAR & setback envelope |
| **Schematic / Competition Architect** | Typing long spatial descriptions; comparing massing options across messy files; paying extra for SaaS AI renders | Live Selection Chip + Viewport Redline Sketch-to-Edit + A/B/C Design Option Cards + BYOK `/render` |
| **Computational / GH Designer** | Switching windows to tweak sliders; debugging red/orange GH nodes blindly; sharing scripts across teams | Inline Live Sliders inside chat + `/grasshopper` graph inspector + portable `Miki Skills` (`SKILL.md`) |
| **Delivery / Technical Architect** | Repetitive layer/block cleanup; manual WWR/GFA audits; broken Make2D/PDF sheets; vendor-locked BIM sync | `/sync` + 3D WWR HUD + `/drawing` Poche/Dimensions/PDF + generalized `/openbim` spatial review + compliant IFC4 |

---

## 3. v1.0 Competitive Matrix vs. Reer AI

| Capability | Reer AI (Closed SaaS) | MikiRhino v0.2.0 | MikiRhino v1.0 Target (Sprint 6 + 7) |
|---|---|---|---|
| **Model & Privacy Sovereignty** | Closed SaaS, vendor pricing | **BYOK + Local DPAPI/Keychain + Built-in MCP** | **Same + Explicit consent for external OSM/AI-render** |
| **In-Process CAD & Undo** | External connector + `Ctrl+Z` | **In-process RhinoCommon + atomic `UndoRecord`** | **Same + non-modal viewport orbit during runs** |
| **Viewport Selection & 3D HUD** | Basic selection awareness | `DisplayConduit` geometry tint | **Live Selection Chip + 3D Screen-Space Metric/Alert HUD** |
| **OSM / Site Context (`/site`)** | Site context workflow | Not implemented | **Overpass / `.osm` / `.geojson` -> local `(0,0,0)` Extrusions + FAR/Setback Audit** |
| **Visual Sketch-to-Edit** | Text + viewport screenshot | Viewport capture + lightbox | **Interactive Canvas Markup (Pen/Box/Arrow/Text) -> Multimodal LLM** |
| **Parametric UX (`/grasshopper`)** | Text commands + GH nodes | `.ghx` parser + live GH adapter | **Declarative Graph IR + Sugiyama Auto-Layout + Visual GH Workbench (SVG Pipeline, Data Tree Badges, Click-to-Heal, Control Deck, Save-as-Skill) + Parametric-First Mode + 4 Architectural Form-Finding Templates** |
| **Multi-Option Exploration** | Linear chat turns | Single active preview | **A/B/C Option Cards (Thumbnails + GFA/WWR Matrix + 1-Click Switch)** |
| **Rendering (`/render`)** | Cloud AI renders & animations | Native viewport styles + PNG capture | **Dual-Mode: Native Styles + BYOK AI Image / Local ComfyUI + Before/After Slider** |
| **2D Drawings (`/drawing`)** | Sections + line weights + sheets + PDF | Section cuts + Make2D + Layout + PDF | **Adds Section Poche Hatch, Baseline Dimension Chains, Titleblock Presets** |
| **BIM & Spatial Verification** | Proprietary Revit sync | Multi-storey `/openbim` + optional IFC4 | **Same + 3D Spatial HUD Callouts for failing rooms/doors** |
| **Skill Ecosystem** | Closed Reer Jigs™ | Open `SKILL.md` (Prompt/Python/GH) | **Same + Live Skills Drawer & Community Pack** |
| **Reproducibility & QA** | Closed internal | 942 .NET + 83 Vitest + `MikiRhinoSelfTest` | **1000+ automated tests + Head-to-head Live BYOK Benchmarks** |

---

## 4. Flagship v1.0 Modules & Acceptance Criteria

### P0-1 (`S6-01`): Live Viewport Selection Chip & 3D Spatial HUD
- **User Story**: As an architect, when I select objects in Rhino, I see a live selection pill above the prompt box and can ask "align these" without typing names or IDs; when `/sync` or `/openbim` finds violations, I see clear 3D text callouts right on the model.
- **Acceptance Criteria**:
  - Debounced (`~150ms`) Rhino selection sync updates `SelectionChip` (`Count`, geometry breakdown, layers), toggleable include/exclude in prompt.
  - `IPreviewConduit` supports `HudCallout` (`ObjectId?`, `AnchorM`, `Label`, `Severity`) and `HudBanner`, rendered in screen-space via `DisplayConduit.DrawForeground`.
  - `sync_compute_wwr` and `openbim_review_spatial` emit structured HUD callouts on violations.

### P0-2 (`S6-02`): `/site` Global OSM & Urban Context Engine
- **User Story**: As an urban/architectural designer, I want to enter a lat/lon (or import a local `.osm`/`.geojson` file) and immediately get clean metric building extrusions, layered roads/water/parks, building `UserText`, surrounding FAR/height stats, and a setback buildable envelope.
- **Acceptance Criteria**:
  - Accurate WGS84 -> local tangent-plane metres `(0,0,0)` projection (`<= 2500m` radius cap).
  - Parses Overpass JSON, `.osm` XML, and `.geojson` into typed `SiteContextModel` with height/level (`* 3.2m`) resolution.
  - **Hard Security Gate**: Remote Overpass queries ALWAYS require explicit user/SafetyGate approval before network access; file size capped (`<= 20 MB`).
  - Generates native `Extrusion` geometry on `Site::Buildings`, curves/surfaces on `Site::Roads::<class>`, `Site::Water`, `Site::Parks`, `Site::Boundary`, plus `SiteUrbanMetricsEngine` FAR/coverage/setback envelope analysis.

### P0-3 (`S6-03`): Visual Sketch-to-Edit & Inline Live Parameter Sliders
- **User Story**: As a designer, I want to grab a viewport snapshot, circle a facade bay with a red arrow + note, and attach it straight to my prompt; when tweaking parametric louvers or GH definitions, I want real sliders inside chat.
- **Acceptance Criteria**:
  - `ViewportMarkupModal`: pure HTML5 `<canvas>` supporting Pen, Box, Arrow, Text, Color, Undo, Clear; composites `<= 1280px` PNG attached to `SendPromptRequest` with camera metadata.
  - `InlineSliderCard`: renders host-pushed `ParameterControlsEvent` sliders with live readouts, debounced preview updates, and explicit **Apply** button through `SafetyGate`.

### P0-4 (`S7-01`): Parametric Graph IR, Auto-Layout Compiler & Parametric-First Mode
- **User Story**: As a computational architect, I want the AI to synthesize clean, auto-laid-out Grasshopper graphs with color-coded stage groups and validated Data Tree operations instead of dead Python Breps or spaghetti wires.
- **Acceptance Criteria**:
  - Typed `GhGraphRecipe` IR (`net8.0`), static `GhRecipeValidator`, Sugiyama `GhAutoLayoutEngine`, and `GhGraphCompiler` producing deterministic `.ghx` and live GH build plans (`gh_build_graph`, `gh_patch_graph`, `gh_bake_outputs`).
  - Composer `Parametric` mode toggle routes form-finding prompts to parametric GH recipes + live sliders.

### P0-5 (`S7-02`): Visual GH Workbench UI, Click-to-Heal Diagnostics & Save-as-Skill
- **User Story**: As a designer, I want a dedicated visual Grasshopper Workbench tab showing stage health, Data Tree badges, clickable red-node auto-fix, grouped parameter decks, 1-click layer baking, and 1-click Save-as-Skill.
- **Acceptance Criteria**:
  - Pure lightweight SVG pipeline / mini node map inside **`Chat | GH Workbench`** tabs (`dist/index.html` gzip `< 200 KB`).
  - Click-to-heal diagnostic routing (`ghDiagnoseNode`), HDA-style grouped Parameter Control Deck synced with 3D Spatial HUD, atomic Bake to Layer, and traversal-safe `GhSkillExporter`.

### P0-6 (`S7-03`): A/B/C Design Option Explorer & 4 Parametric Architectural Form-Finding Templates
- Side-by-side option comparison cards with viewport thumbnails + GFA/WWR/OpenBIM metrics, 1-click Rhino preview switching via `DisplayConduit`, atomic Commit/Discard, and 4 validated architectural form-finding templates under `skills/parametric/` (twisted tower, solar courtyard, waffle canopy, adaptive facade).

### P1-1 (`S8-01`): Industrial GH Catalog (75+), Binary `.gh` Reader & Messy-Canvas Auto-Tidy/Explain
- Expand `GhComponentCatalog` to 75+ verified Rhino 8/9 components, parse binary `.gh` archives in pure `net8.0` alongside `.ghx`, and expose `gh_tidy_and_explain` + 1-click **Auto-Tidy & Explain** in GH Workbench (semantic stage grouping, slider renaming, Sugiyama re-layout, bilingual logic summary).

### P1-2 (`S8-02`): Pure-RhinoCommon Solar/View Analysis & Metric Goal-Seek Optimizer
- Deterministic NOAA sun-hour & Sky View Factor ray-casting (`analysis_solar_hours`, `analysis_view_quality`, vertex heatmap + 3D HUD) plus `parametric_goal_seek` constrained solver outputting compliant A/B/C candidates straight into Option Explorer (`/analyze`).

### P1-3 (`S8-03`): Pro `/drawing` Documentation, Provider Onboarding Presets & Design Constraints Pinboard
- Automatic section cut poche hatch fills, baseline orthogonal dimension chains, elevation markers, configurable A3/A1/ArchD titleblocks, 1-click provider presets + safe connection test in `SettingsModal`, and persistent per-document Design Constraints Pinboard injected into every `ModelingSession` turn.

### P1-4 (`S9-01`): Magpie Bidirectional Auto-Handshake & Marketplace Bridge
- User-ACL loopback MCP discovery descriptor (`mcp-bridge.json`), optional auto-start bridge, first-class `MagpieGateway` 1-click preset & live probe, and clean thin-bridge architecture contract (`docs/architecture/MAGPIE-BRIDGE.md`) to supersede legacy `mikidaren/Magpie-Rhino` with a pure Marketplace connector pointing to MikiRhino.

### P1-5 (`S9-02`): Apple Liquid Glass UI & Tri-Mode Adaptive Theme
- Full Apple Liquid Glass design system supporting `System` (default) / `Light Frost` / `Dark Glass`, layered frosted refraction, specular hairline borders, floating pill segmented controls & tactile sliders, WCAG AA contrast, reduced-transparency/motion accessibility fallbacks, and gzip `< 70 KB`.

### P1-6 (`S9-03`): Pluggable Skill Engine (`find_skills`/`activate_skill`) & 4 Built-in AEC Toolkit Packs
- Weighted bilingual skill search (`find_skills`), progressive tool disclosure (`activate_skill`), plug/unplug toggles in `SkillsDrawer`, and pure `net8.0` `MikiRhino.Tools.Toolkit` + 4 pluggable AEC packs (`panelize`, `diagram`, `cad-clean`, `terrain`).

### Backlog (`S10-01`): `/render` Dual-Mode BYOK AI Rendering (Deferred)
- Viewport depth/clay/line capture routed (after explicit confirmation) to user-configured **Gemini Image / OpenAI Image / local ComfyUI HTTP endpoint**, with interactive before/after split slider and non-overwrite PNG/JPG export.

---

## 5. Non-Functional & Governance Bars

1. **Zero RhinoAI / `_MCPStart` Coupling**: All v1.0 host integrations stay strictly in-process via `ICadHost` and `RhinoCommon` (Rhino 8.20+ & 9.0 Windows; macOS architecture-ready).
2. **Zero GPL Contamination**: Pure MIT/Apache/BSD/ISC dependencies only.
3. **Zero Credential Exposure**: Secrets stay behind `ISecretStore`; `UiBridgeCodec` strictly rejects raw secrets.
4. **UI Budget & Localization**: Single-file `ui/dist/index.html` stays `< 200 KB` gzipped; 100% `en` (default) & `zh-CN` key parity enforced in CI.
