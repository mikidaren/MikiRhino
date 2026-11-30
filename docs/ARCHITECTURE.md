# MikiRhino Architecture

## 1. Strategic Design Goals

MikiRhino is engineered to match and surpass commercial agentic CAD workspaces (such as Reer AI) while remaining open-core (MIT), BYOK, deterministic, and cross-platform ready:

1. **Zero Fragile Reflection & Rhino 8/9 Dual-Target**: Eliminate dependence on Rhino 9's internal `RhinoAIHost` or external `_MCPStart` TCP listeners. Core CAD tools run **in-process** via `ICadHost` and `RhinoCommon`. By targeting `net8.0-windows` with `RhinoTarget=rh8|rh9` (`RhinoCommon 8.11.24254.15001` as the default `rh8` target, verified against both Rhino 8.30 and Rhino 9.0 `.runtimeconfig.json` profiles), a single plugin binary runs natively in both Rhino 8 SR11+ and Rhino 9, with `-p:RhinoTarget=rh9` available for Rhino 9 API verification.
2. **Testability in Cloud / Linux CI**: Keep 80%+ of domain logic (`Core`, `Providers`, `Agent`, `Skills`, `Host.Abstractions`) in pure `net8.0` with **zero `RhinoCommon` dependency**, so ChatGPT Cloud agents and GitHub Actions can compile and run deep test suites on Linux.
3. **Visual Safety & Reversibility**: Wrap every modifying turn in an atomic `UndoRecord` and support pre-apply `DisplayConduit` geometry previews (green = add, amber = modify, red = delete).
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
        InProc["In-Process RhinoCommon Tool Host (Rhino 9 Win primary; R8/Mac ready)"]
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
- **`ICadHost`**: Exposes document identity (`DocumentSerial`), scene queries, object selection/zoom, viewport capture, geometry inspection, and explicitly bound Python execution (`__rhino_doc__`). Dual-targeted via `RhinoTarget=rh8|rh9`: `rh8` (`RhinoCommon 8.11.24254.15001` on `net8.0-windows`) runs natively across both Rhino 8 SR11+ and Rhino 9 (confirmed against Rhino 8.30 and Rhino 9.0 `.runtimeconfig.json` host roll-forward configs), while `rh9` compiles against `RhinoCommon 9.0.26132.12305-wip`. macOS support remains cleanly decoupled behind `ICadHost`.
- **`ITransactionScope`**: Maps to `RhinoDoc.BeginUndoRecord` / `EndUndoRecord`. Guarantees one turn = one `Ctrl+Z` undo entry, with rollback/cleanup on exception.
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
