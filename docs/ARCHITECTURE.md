# MikiRhino Architecture

## 1. Strategic Design Goals

MikiRhino is engineered to match and surpass commercial agentic CAD workspaces (such as Reer AI) while remaining open-core (MIT), BYOK, deterministic, and cross-platform ready:

1. **Zero Fragile Reflection & Rhino 8/9 Dual-Target**: Eliminate dependence on Rhino 9's internal `RhinoAIHost` or external `_MCPStart` TCP listeners. Core CAD tools run **in-process** via `ICadHost` and `RhinoCommon`. The plugin targets `net8.0-windows` with `RhinoTarget=rh8|rh9`: the default SDK is `RhinoCommon 8.21.25188.17001`, and `-p:RhinoTarget=rh9` compiles against `9.0.26300.9401`. The minimum runtime baseline is **Rhino 8.20+ (.NET 8 default)** or Rhino 9. The default SDK and inferred Yak distribution target Rhino 8.21+; native viewport and script behavior still require Rhino smoke tests.
2. **Testability in Cloud / Linux CI**: Keep 80%+ of domain logic (`Core`, `Providers`, `Agent`, `Skills`, `Host.Abstractions`) in pure `net8.0` with **zero `RhinoCommon` dependency**, so ChatGPT Cloud agents and GitHub Actions can compile and run deep test suites on Linux.
3. **Visual Safety & Reversibility**: Wrap every synchronous CAD commit batch in an atomic `UndoRecord` and support pre-apply `DisplayConduit` geometry previews (green = add, amber = modify, red = delete). Keep the panel docked during streaming and approval waits so viewport navigation remains available. External object edits invalidate pending previews before further writes.
4. **Open Skill Ecosystem**: Treat parametric definitions, Python scripts, and firm drawing standards as portable **Miki Skills (`SKILL.md`)** rather than proprietary server-side "Jigs".

---

## 2. Five-Layer System Architecture

```mermaid
flowchart TB
    subgraph L5["L5 · Embedded Panel UI (ui/ -> Vite + TS single-file bundle)"]
        Chat["Chat Stream / Slash Commands / Plan Cards"]
        Diff["Object Diff Navigator / Live Token & Cost Meter"]
        Settings["Provider Settings (Write-only Secret Input) & Skills Drawer"]
    end

    subgraph L4["L4 · Agent Orchestration & Safety (MikiRhino.Agent)"]
        Session["ModelingSession (Plan -> Preview -> Commit -> Verify)"]
        Workflow["ProjectWorkflow (Scale Basis Gate, Readback & Failure Tracking)"]
        Ctx["ModelingContextProjection (3-Tier Scene Graph + Viewport Dedupe)"]
        Meter["ModelingRunMeter & ChatUsage"]
        Gate["SafetyGate (Ask / YOLO + Non-bypassable Gates)"]
    end

    subgraph L2["L2 · Unified Model Router (MikiRhino.Providers)"]
        OAI["OpenAiCompatibleProvider"]
        Claude["AnthropicMessagesProvider (Prompt Cache)"]
        Gemini["GeminiProvider"]
        Magpie["MagpieGatewayPreset"]
    end

    subgraph L3["L3 · Modular AEC Tools & Miki Skills (MikiRhino.Skills + Packs)"]
        Skills["Miki Skills Engine (SKILL.md + Script/GH Adapters)"]
        CoreCAD["Core CAD (/sync Layer, Block & Metric Audits)"]
        Draw["Drawing Pack (/drawing Sections, Make2D, Layout, PDF)"]
        GH["Grasshopper Pack (/grasshopper Graph & Slider Edits)"]
        BIM["OpenBIM & Reviewer (Miki-GrasshopperWarehouse + Optional IFC4)"]
    end

    subgraph L1["L1 · CAD Host & Preview Layer (MikiRhino.Host.Abstractions -> MikiRhino.Plugin)"]
        InProc["In-Process RhinoCommon Tool Host (Rhino 8.20+ / 9 Windows)"]
        Undo["Atomic UndoRecord Transaction Scope"]
        Conduit["Viewport DisplayConduit Preview & Diff Highlight"]
        MCP["Optional Standard MCP Server (External Client Interop)"]
    end

    L5 <--> L4
    L4 <--> L2
    L4 <--> L3
    L3 <--> L1
```

---

## 3. Dependency Rules

```text
MikiRhino.Plugin (net8.0-windows, RhinoTarget=rh8|rh9)
  ├── MikiRhino.Agent
  │     ├── MikiRhino.Core
  │     ├── MikiRhino.Providers ──► MikiRhino.Core
  │     ├── MikiRhino.Skills    ──► MikiRhino.Core
  │     └── MikiRhino.Host.Abstractions ──► MikiRhino.Core
  └── (Composition Root: wires RhinoCommon ICadHost, DPAPI ISecretStore, Eto WebView)
```

No assembly below `MikiRhino.Plugin` may reference `RhinoCommon`, `Eto`, or `WindowsBase`.

---

## 4. Key Subsystems

### 4.1 L1 — In-Process Host, Atomic Transactions & Preview Conduit
- **`ICadHost`**: Exposes document identity (`DocumentSerial`), scene queries, object selection/zoom, viewport capture, geometry inspection, and explicitly bound Python execution (`__rhino_doc__`). Dual-targeted via `RhinoTarget=rh8|rh9`: `rh8` references `RhinoCommon 8.21.25188.17001`, while `rh9` references `9.0.26300.9401`. Both use `net8.0-windows` and exclude Rhino-provided runtime assemblies. The minimum runtime baseline is Rhino 8.20+ (.NET 8 default) or Rhino 9; the default SDK/Yak tag starts at 8.21. macOS support remains decoupled behind `ICadHost`.
- **`ITransactionScope`**: Maps each synchronous CAD commit batch to `RhinoDoc.BeginUndoRecord` / `EndUndoRecord`, with rollback/cleanup on exception. Each successful batch has its own undo entry. No record spans model latency or user approval waits; cancelling a later step does not undo earlier committed batches or manual user edits.
- **`DocumentMutationGuard`**: Distinguishes host mutation scopes from external document edits. Object edits during an active preview/wait invalidate the pending preview and prevent blind Apply until the scene is re-evaluated. Camera-only navigation does not change the modeling revision.
- **`IPreviewConduit`**: Renders transient `DisplayConduit` geometry overlays in Rhino viewports before committing destructive or structural changes, and highlights diff targets when clicked in the UI.

### 4.2 L2 — Multi-Provider Router & Secret Isolation
- **`IModelProvider`**: Unified streaming + tool-calling contract normalizing OpenAI `/chat/completions`, Anthropic `/v1/messages` (including `cache_control: ephemeral` and cache-read token reporting), Google Gemini, and local Magpie gateways.
- **`ISecretStore`**: Secrets are stored outside JSON settings (Windows DPAPI CurrentUser in production, `InMemorySecretStore` in tests, pluggable for macOS Keychain). Secrets never cross into WebView JS state.

### 4.3 L3 — Miki Skills (`SKILL.md`)
- Portable directories containing `SKILL.md` (YAML frontmatter + Markdown instructions) and optional relative scripts/Grasshopper templates.
- Loaded deterministically from:
  1. Built-in plugin skills (`skills/builtin/`)
  2. User global directory (`~/.config/miki-rhino/skills/`)
  3. Active Rhino project directory (`.miki-rhino/skills/`)
- Projected simultaneously into UI `/slash` autocomplete commands and LLM tool definitions.
- Python skills revalidate their entry-script boundary immediately before dispatch, receive the explicitly bound `__rhino_doc__` and JSON-decoded `__miki_args__`, and follow the same approval and atomic commit rules as native tools.

### 4.4 L4 — Context Projection & Run Metering
- **3-Tier Scene Projection**:
  - Tier 0 (always attached): Document units, tolerance, active viewport name, layer counts, selection count.
  - Tier 1 (on demand): Layer tree, block definitions, selected object summaries.
  - Tier 2 (targeted): Exact bounding boxes, NURBS/Brep validity, solid volumes, and through-openings for specific object IDs.
- **Viewport Deduplication**: Identical consecutive viewport captures in message history are replaced with compact hash placeholders without stripping tool outputs or approval records.
- **Metering**: `ModelingRunMeter` tracks exact provider usage, unmeasured call counts, payload JSON bytes, wall/model/first-token latencies, tool dispatches, and approval/decline counts.

### 4.5 L5 — Embedded Frontend Bridge
- Built with Vite + TypeScript into a single self-contained `ui/dist/index.html` embedded in `MikiRhino.Plugin`.
- Communicates over a strictly typed JSON message envelope (`request` / `event` / `response`) with zero credential leakage and full `en` / `zh-CN` localization.
- The same WebView stays inside the docked panel throughout a run. Synchronous CAD commits do not pump UI messages into an open Undo record; streaming and approval waits leave viewport navigation available.
