# AGENTS.md — Engineering Constitution for AI Contributors

This repository is engineered through strict spec-driven development. Every AI contributor (including ChatGPT Cloud / Codex agents) MUST read and obey these rules before modifying any file.

---

## 1. Role & PR Scope Rules

1. **One Spec Per PR**: Implement strictly **one** specification file from `docs/specs/S*.md` per Pull Request.
2. **Respect Boundaries**: Do NOT refactor unrelated modules, rename public contracts defined in other specs, or modify architecture layer dependencies without an explicit spec change.
3. **Target PR Size**: Keep PRs focused and reviewable (aim for <= 600 lines of hand-written logic per PR unless scaffolding a new project/UI).

---

## 2. Solution & Project Layout

| Project / Directory | Target Framework | Responsibility |
|---|---|---|
| `src/MikiRhino.Core` | `net8.0` | Shared domain records, endpoint config validation, `ISecretStore`, settings persistence, i18n keys |
| `src/MikiRhino.Providers` | `net8.0` | `IModelProvider`, `ModelProviderRouter`, OpenAI-compatible, Anthropic (with Prompt Cache), Gemini, Magpie preset |
| `src/MikiRhino.Host.Abstractions` | `net8.0` | `ICadHost`, `ITransactionScope`, `IPreviewConduit`, `IToolRegistry`, `DocumentSnapshot` (**ZERO `RhinoCommon` dependency**) |
| `src/MikiRhino.Agent` | `net8.0` | `ModelingSession`, `ProjectWorkflow`, `ModelingContextProjection`, `ModelingRunMeter`, `ChatUsage`, `SafetyGate` |
| `src/MikiRhino.Skills` | `net8.0` | Open Miki Skills (`SKILL.md`) parser, validator, catalog, slash-command & tool projection |
| `src/MikiRhino.Plugin` | `net8.0-windows` (`EnableWindowsTargeting=true`) | Composition root, dual-target via `RhinoTarget` (`rh8` default referencing `RhinoCommon 8.21.25188.17001`; `rh9` referencing `RhinoCommon 9.0.26300.9401`, both with `ExcludeAssets="runtime"`), In-Process Tool Host, docked Eto Panel & WebView. Minimum runtime: Rhino 8.20+ (.NET 8 default) or Rhino 9; default SDK and Yak distribution target Rhino 8.21+ |
| `ui/` | Node 22 / Vite + TS | Modular embedded panel UI compiled into single-file `dist/index.html`, full i18n (`en` default + `zh-CN`) |
| `skills/builtin/` | Markdown + Metadata | Built-in architectural skills (`sync`, `drawing`, `audit`) |
| `tests/` | `net8.0` + Vitest | Unit & contract tests mirroring each project |

**Strict Dependency Direction**:
- `MikiRhino.Core` -> no internal project references.
- `MikiRhino.Host.Abstractions` -> `MikiRhino.Core` (or standalone; zero RhinoCommon).
- `MikiRhino.Providers` -> `MikiRhino.Core`.
- `MikiRhino.Skills` -> `MikiRhino.Core`.
- `MikiRhino.Agent` -> `MikiRhino.Core`, `MikiRhino.Providers`, `MikiRhino.Host.Abstractions`, `MikiRhino.Skills`.
- `MikiRhino.Plugin` -> `MikiRhino.Agent`, `MikiRhino.Host.Abstractions`, `MikiRhino.Providers`, `MikiRhino.Skills`, `MikiRhino.Core`, plus `RhinoCommon`.

---

## 3. Hard Architectural Redlines (Never Violate)

1. **NO RhinoAI Reflection / `_MCPStart` Dependency**: Core CAD inspection and modeling MUST execute in-process via `ICadHost` and `RhinoCommon`. Never call `Rhino.AI.RhinoAIHost` via reflection or shell out to `_MCPStart` for core functionality.
2. **Explicit Document Binding**: Generated or embedded Rhino scripts MUST bind the target document explicitly (`__rhino_doc__` / `RhinoDoc` serial verification). NEVER rely on `scriptcontext.doc` or implicit `rhinoscriptsyntax` document state.
3. **Atomic Undo Transactions**: Every modifying CAD commit batch MUST run inside an explicit `ITransactionScope` (`BeginUndoRecord` / `EndUndoRecord`) that guarantees rollback/cleanup on exception or cancellation. Never hold an Undo record across a model request or asynchronous approval wait. The panel stays docked; `DocumentMutationGuard` invalidates pending previews after external object edits. Earlier committed batches remain after a later cancellation or stale-preview abort.
4. **Secret Isolation**: Raw API keys MUST NEVER enter `panel.html` / WebView state, LLM prompts, structured logs, telemetry, or diagnostics. All secrets live behind `ISecretStore`.
5. **Network & Config Security**:
   - Remote endpoints MUST use `https://`; `http://` is permitted ONLY for loopback (`localhost`, `127.0.0.1`, `::1`).
   - Disable automatic HTTP redirects (`AllowAutoRedirect = false`) and system proxies on model API clients by default.
   - Persist non-secret settings atomically (write temp file + atomic replace).
6. **License Hygiene**: NEVER add GPL/AGPL dependencies (or NuGet/npm packages with copyleft licenses) to the core plugin or runtime. Allowed licenses: MIT, Apache-2.0, BSD-2/3-Clause, ISC, MPL-2.0 (with notice).
7. **Internationalization (i18n)**: All user-facing UI strings, error messages, and workflow prompts MUST be English by default and routed through i18n keys (`en` + `zh-CN`). Do NOT hardcode Chinese-only strings in C# or TypeScript.
8. **Verification Honesty**: NEVER fake passing tests, skip/weaken assertions, or catch-and-ignore failures to make CI pass. Read `docs/reference/legacy-invariants.md` before changing workflow, metering, or geometry rules.

---

## 4. Required Verification Before Opening a PR

Run the applicable commands for everything you touched and paste verbatim results + `git diff --stat` into your PR summary:

- **.NET changes** (once `MikiRhino.sln` exists):
  ```bash
  dotnet restore MikiRhino.sln
  dotnet build MikiRhino.sln -c Release --no-restore
  dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
  ```
- **UI changes** (once `ui/package.json` exists):
  ```bash
  cd ui
  npm ci
  npm test
  npm run build
  ```
