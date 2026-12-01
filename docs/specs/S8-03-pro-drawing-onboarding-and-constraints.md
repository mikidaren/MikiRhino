# Spec S8-03: Pro `/drawing` Documentation, Provider Onboarding Presets & Design Constraints Pinboard

**Status**: Ready to Execute (Sprint 8 — Wave 1, parallel with `S8-01` & `S8-02`)  
**Branch**: `feat/s8-03-pro-drawing-onboarding-and-constraints` (base: `main`)  
**Dependencies**: Merged Sprint 7  
**Target PR Scope**:
- `src/MikiRhino.Tools.Drawing/` (`Models/ProDrawingModels.cs`, `Engines/SectionPochePlanner.cs`, `Engines/DimensionChainPlanner.cs`, `Engines/TitleblockTemplateEngine.cs`, `DrawingToolDefinitions.cs`, `Localization/DrawingI18n.cs`)
- `src/MikiRhino.Core/Configuration/` (`ProviderPresets.cs`, `DesignConstraint.cs`)
- `src/MikiRhino.Agent/` (`Session/ModelingSession.cs`, `Workflow/ModelingRunOptions.cs`, `Localization/AgentI18n.cs`)
- `src/MikiRhino.Host.Abstractions/Bridge/` (`ConstraintsAndOnboardingContracts.cs` [new file], additive `UiBridgeEnvelope.cs`)
- `src/MikiRhino.Plugin/` (`Host/DrawingToolsAdapter.cs`, `UI/MikiRhinoPanel.Constraints.cs` [new file], `UI/MikiRhinoPanel.cs`, `MikiRhino.Plugin.csproj` / `scripts/build-yak.ps1` if cleaning up Yak name warning safely)
- `ui/` (`src/components/SettingsModal.ts`, `src/components/ConstraintsPinboard.ts` [new file], `src/main.ts`, `src/bridge/protocol.ts`, `src/bridge/hostBridge.ts`, `src/state/store.ts`, `src/styles/theme.css`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/onboardingAndConstraints.test.ts`)
- `tests/MikiRhino.Tools.Drawing.Tests/ProDrawingEnginesTests.cs`, `tests/MikiRhino.Agent.Tests/DesignConstraintsSessionTests.cs`, `tests/MikiRhino.Host.Tests/ConstraintsAndOnboardingBridgeTests.cs`

---

## 1. Objective

Close the final everyday AEC usability & delivery gaps without bloating into AI rendering:
1. **Pro `/drawing` Documentation**: section cut **Poche hatch fills**, non-overlapping orthogonal **baseline dimension chains + elevation level markers**, and **A3 / A1 / ArchD titleblock templates** (all deterministic, atomic `UndoRecord`, behind `SafetyGate`).
2. **Zero-Friction Provider Onboarding (`SettingsModal.ts` + `ProviderPresets.cs`)**: 1-click preset selector (OpenAI, Anthropic, Google Gemini, DeepSeek, Qwen, Local Ollama, Custom) + safe **"Test Connection"** round-trip verification (zero secret exposure).
3. **Persistent Design Constraints Pinboard (`ConstraintsPinboard.ts` + `ModelingSession`)**: per-document pinned hard constraints (Max Height, GFA Target, Setback, WWR, Custom rule) automatically injected into every LLM turn so long sessions never drift away from brief requirements.
4. **Yak Packaging Polish**: eliminate or cleanly resolve the non-blocking Yak `Content name doesn't match manifest` warning if safely compatible with Rhino 8/9 loading (without breaking `test-packaging.ps1` or plugin assembly resolution).

---

## 2. Out of Scope & Architectural Redlines

- **Zero `RhinoCommon` references** outside `MikiRhino.Plugin` (`MikiRhino.Tools.Drawing` & `MikiRhino.Core` stay pure `net8.0`).
- **Zero secret exposure**: `ProviderPresets` NEVER ships API keys; `TestConnection` never reflects raw API keys, Authorization headers, or provider error bodies into `ConnectionTestedEvent` or WebView; constraint texts MUST stay sanitized (`<= 256` chars, redacted if secret patterns appear).
- **Minimal Conflict Hygiene**: Keep new host/bridge/UI modules in dedicated files (`ConstraintsAndOnboardingContracts.cs`, `MikiRhinoPanel.Constraints.cs`, `ConstraintsPinboard.ts`), limiting shared edits (`UiBridgeEnvelope.cs`, `MikiRhinoPanel.cs`, `protocol.ts`, `hostBridge.ts`, `store.ts`, `en.ts`, `zh-CN.ts`) to small additive blocks.
- **Single-file UI gzip `< 200 KB`** & **100% `en`/`zh-CN` key parity**.

---

## 3. Exact Contracts & Specifications

### 3.1 Pro `/drawing` Documentation Engines (`src/MikiRhino.Tools.Drawing/`)
- **`SectionPochePlanner.cs`**:
  - Given closed section cut loops (`Point2D[]` vertices), uses signed-area / point-in-polygon winding containment to group outer boundary loops with their nested inner void loops (courtyards/shafts), returning `SectionPochePlan[]` (`OuterLoop`, `InnerHoleLoops`, `PatternName`: `"Solid" | "ANSI31" | "DiagonalCross"`, `PatternScale`, `LayerName: "Drawing::Section::Poche"`).
- **`DimensionChainPlanner.cs`**:
  - Given ordered bay/wall coordinates & bounding box, emits clean multi-tier orthogonal `DimensionChainPlan` items (`Tier 1`: segment bay dimensions, `Tier 2`: total overall span) along `Top | Bottom | Left | Right` edges with strict minimum offset separation so text/extension lines never overlap, plus `ElevationMarkerPlan[]` (`LevelM`, formatted `"+4.200"` / `"±0.000"`, datum label).
- **`TitleblockTemplateEngine.cs`**:
  - Supports `A3` (`420x297mm`), `A1` (`841x594mm`), and `ArchD` (`914.4x609.6mm`) presets (`Landscape | Portrait`), computing outer border, printable inner margin frame, titleblock data boxes (`Project`, `DrawingTitle`, `SheetNumber`, `Scale`, `Date`, `Revision`), north arrow polyline, and metric graphic scale bar — strictly validating all coordinates fall inside sheet bounds.
- **Tool Extensions (`DrawingToolDefinitions.cs` & `DrawingToolsAdapter.cs`)**:
  - Extend `drawing_create_section` with optional `includePoche` (`bool`) + `pochePattern`;
  - Add `drawing_add_dimensions` (`Destructive: true`: orthogonal bay/overall chains + optional elevation markers onto `Drawing::Dimensions`);
  - Extend `drawing_create_layout` with optional `titleblockPreset` (`"None" | "A3" | "A1" | "ArchD"`) + metadata fields (`projectName`, `sheetNumber`, `drawingTitle`).

### 3.2 Provider Onboarding Presets & Safe Connection Test (`ProviderPresets.cs` & `SettingsModal.ts`)
- **`ProviderPresets.cs`**: curated readonly catalog of validated endpoints (`OpenAI`, `Anthropic`, `Google Gemini`, `DeepSeek`, `Qwen`, `Ollama (Local)`), returning `{ Id, Label, LabelZh, ProviderKind, DefaultBaseUrl, SuggestedModelId, RequiresApiKey }`.
- **Bridge**:
  - `TestConnectionRequest` (`"testConnection"`): `{ ProviderKind, BaseUrl, ModelId, ApiKey? }` (validates URL via `EndpointValidator`; uses supplied key in memory only for that call OR falls back to stored secret in `ISecretStore` if omitted, zero disk persistence side-effects unless user clicks Save!).
  - `ConnectionTestedEvent` (`"connectionTested"`): `{ Ok: bool, LatencyMs: int, ModelCount: int, Message: string }` (strictly localized/sanitized — zero raw URLs/keys/stack traces in error messages).
- **`SettingsModal.ts`**: adds a crisp preset selector bar (`"Quick Preset"`) + **"Test Connection"** button with inline status pill.

### 3.3 Persistent Design Constraints Pinboard (`DesignConstraint.cs` & `ConstraintsPinboard.ts`)
- **`DesignConstraint` (`MikiRhino.Core`)**: `{ string Id, string Label, string RuleText, bool Enabled = true, string Status = "Unknown" }` (`"Unknown" | "Pass" | "Fail"`), max `16` items per document, `RuleText <= 256` chars, stored sanitized per document beside session summaries (never storing secrets).
- **Bridge**:
  - UI -> Host: `UpdateConstraintsRequest` (`"updateConstraints"`): `{ DocumentId, Constraints: DesignConstraint[] }`
  - Host -> UI: `ConstraintsUpdatedEvent` (`"constraintsUpdated"`): `{ DocumentId, Constraints: DesignConstraint[] }` (plus optional `Constraints` field on `HydratedEvent`).
- **`ModelingSession.cs`**: accepts optional `IReadOnlyList<DesignConstraint>? Constraints` on `ModelingRunOptions`. Whenever any enabled constraints exist, injects a clearly delimited localized `session.constraintsPrompt` section (`[PINNED DESIGN CONSTRAINTS]`) into every model call's system prompt!
- **`ConstraintsPinboard.ts`**: lightweight collapsible bar above/beside the Composer showing active constraint pills (e.g., `H <= 120m`, `GFA 38-40k m²`), `+ Add Constraint` inline row, toggle enable/disable, remove, and Pass/Fail indicator dot.

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Tools.Drawing.Tests/ProDrawingEnginesTests.cs`:
   - `SectionPochePlanner` pairs outer boundary + inner courtyard hole without duplicating outer rings; rejects self-intersecting/open loops cleanly.
   - `DimensionChainPlanner` creates non-overlapping Tier 1 & Tier 2 lines with exact metric labels and elevation `±0.000` formatting.
   - `TitleblockTemplateEngine` generates valid geometry & cells strictly inside bounds for `A3`, `A1`, and `ArchD`.
2. `tests/MikiRhino.Agent.Tests/DesignConstraintsSessionTests.cs`:
   - Verifies enabled constraints inject into `ModelingSession` system prompt across turns while disabled constraints are excluded and oversized/secret-bearing constraints are rejected/redacted.
3. `tests/MikiRhino.Host.Tests/ConstraintsAndOnboardingBridgeTests.cs`:
   - `UiBridgeCodec` round-trips `TestConnectionRequest`, `ConnectionTestedEvent`, `UpdateConstraintsRequest`, `ConstraintsUpdatedEvent`; enforces `<= 16` constraints & `<= 256` char bounds; ensures `TestConnectionRequest.ToString()` redacts `ApiKey`.
4. `ui/tests/onboardingAndConstraints.test.ts` & `i18n.test.ts`:
   - Selecting a preset populates `providerKind`/`baseUrl`/`modelId` without touching `apiKey`; clicking Test Connection dispatches `testConnection`; adding/toggling constraints in `ConstraintsPinboard` updates store and dispatches `updateConstraints`; 100% `en`/`zh-CN` parity; gzip `< 200 KB`.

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
Zero compile warnings, zero errors on both `rh8` and `rh9`, Ubuntu + Windows CI green, packaging checks green, single-file UI gzip `< 200 KB`.
