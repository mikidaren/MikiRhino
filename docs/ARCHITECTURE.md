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
- **`ISecretStore`**: Secrets are stored outside JSON settings. `SecretStoreFactory.CreateDefault(secretsDirectory)` selects Windows DPAPI CurrentUser or macOS Keychain and rejects other platforms with `core.secretStoreUnsupported`. `InMemorySecretStore` is available for tests; the factory never selects it. Secrets never cross into WebView JS state.

#### macOS secret-store and packaging readiness

`MacOsKeychainSecretStore` uses `/usr/bin/security` with service `com.mikidaren.mikirhino` and the exact profile identifier as its account. The native constructor requires macOS. Its injectable runner lets Linux and Windows tests inspect the real command construction and failure handling without invoking Keychain.

Writes send one `add-generic-password -U` command through the redirected stdin of `security -i`, then close stdin. The secret never appears in process arguments. Account quotes and backslashes are escaped for Apple's interactive tokenizer. Secret values use a versioned `miki:v1:` Base64 payload so Unicode and control characters round-trip through `find-generic-password -w`; Keychain provides the storage protection. Commands are limited to fewer than 4096 UTF-8 bytes, including the final newline, to fit [Apple's interactive input buffer](https://github.com/apple-oss-distributions/Security/blob/main/SecurityTool/macOS/security.c). Larger values fail with `secret.keychainInputTooLarge` before a process starts. Reads and deletes use an argument list, and only item-not-found is treated as an absent secret. Process stderr is drained without logging, and errors never retain process output or inner exceptions. Cancellation terminates and reaps an active process.

All release and packaging scripts target Windows PowerShell 5.1 and PowerShell 7+. They use BOM-free UTF-8 writes, literal paths, explicit compression assembly loading, and APIs available in .NET Framework. SHA-256, complete-file inventory, reparse-point rejection, dependency licenses, embedded UI integrity, test suites, and offline benchmark gates remain enabled. Windows CI invokes the real `powershell.exe` 5.1 for release verification and package/install tests in addition to `pwsh`.

The plugin remains `net8.0-windows`, and `build-yak.ps1` produces Windows packages with `--platform win`. A macOS release still needs a supported plugin target/build, a separate Yak macOS distribution, and native Eto WebView verification. Before claiming macOS support, run Keychain create/update/read/delete and permission-denied/cancellation checks using disposable profiles, inspect process arguments during a write, and verify the docked panel's bridge, localization, secret input, viewport focus, and reload behavior in Rhino for macOS. These Linux/Windows contract tests do not establish that native host behavior.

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


## 5. Proposed AI-Native Design Studio extensions (Sprints 12–14; not implemented)
The existing five-layer boundary remains authoritative. These are additive design contracts, not claims of delivered runtime capabilities.

| Capability | Domain ownership | Host/UI boundary |
|---|---|---|
| S12-01 | Existing Grasshopper catalog, recipe validator and compiler with injected descriptor resolver | Plugin owns GH SDK discovery; bounded read-only registry exposed to Agent/MCP |
| S12-02 | Existing patch plan, scope validation, immutable protected-state fingerprints | Plugin owns targeted patch, checkpoint, UI-thread solve, rollback and readback; existing Workbench |
| S13-01 | Versioned LiveModel recipe, parameter schema, output-role and revision metadata | Plugin persists document-owned metadata and regenerates changed geometry through existing transactions; existing parameter deck |
| S14-01 | Project manifest, constraint store, decision/source provenance and bounded retrieval | Existing local project store, explicit project/document binding, safe path and atomic writes |
| S14-02 | Skill parser/catalog/exporter with versioned native workflow bundles | Existing Skills Drawer and shared tool registry; explicit trust and consent for imports |

No second GH compiler, no GH SDK reference in pure domain assemblies, no direct UI bypass of native tools, no cloud/DB/account requirement. Keep raw project text out of global prompts; select relevant source-linked entries only. Local plugin discovery does not authorize execution. Unknown type/port or changed dependency fingerprints fail closed. Protection applies to structural state and affected downstream outputs; do not silently change protected content. Model edits and native undo must restore linked metadata together with geometry. Document and GH revision checks must apply equally to internal Agent and external authenticated MCP calls. Default YOLO does not override explicit trust, destructive external-file consent or identity/transaction checks.

Persistent identity (project/document/model/object role) is distinct from runtime Rhino serial, GH document identity and edit revision. All mutations must be bound to the correct open document; no implicit active-document fallback. Do not hold Rhino undo records across LLM calls. Keep UI single-button/minimal, reuse Workbench, parameter deck, project constraint surface and Skills Drawer; gzip <70 KB, en/zh-CN parity. No official RhinoAI assembly/reflection dependency; S18 is a separately reviewed optional interoperability boundary only.
