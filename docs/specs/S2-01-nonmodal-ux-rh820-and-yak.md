# Spec S2-01: Non-Modal Docked Preview UX, Rhino 8.21+ Alignment, Python Skills & Yak Packaging

**Status**: Ready for ChatGPT Cloud (Sprint 2 — **Wave 1, must land first**)  
**Dependencies**: Milestone 0 merged on `main`  
**Target PR Scope**: `src/MikiRhino.Plugin` (`MikiRhinoPanel.cs`, `MikiRhinoPlugin.csproj`, `SkillToolRegistry.cs`, `InProcessCadTools.cs`), `src/MikiRhino.Host.Abstractions`, `tests/MikiRhino.Host.Tests`, `rhino-package/manifest.yml`, `scripts/build-yak.ps1`, `scripts/install-local.ps1`, plus doc baseline alignment (`AGENTS.md`, `README.md`, `docs/ARCHITECTURE.md`).

---

## 1. Objective

Resolve the Milestone 0 Staff-Architect review findings and ship production-ready Milestone 1 foundations:
1. **Non-Modal Docked Panel UX**: Eliminate the modal `_runDialog` wrapper in `MikiRhinoPanel.cs` so architects stay inside the docked panel and can freely **orbit, pan, zoom, and inspect** `DisplayConduit` geometry previews in the Rhino viewport during a run.
2. **Rhino 8.21+ & 9.0 Runtime Alignment**: Upgrade the `rh8` `RhinoCommon` package reference from `8.11.24254.15001` to **`8.21.25188.17001`** (covering Rhino 8.20+, where McNeel enables `.NET 8` by default) and align `rh9` to **`9.0.26300.9401`** (matching Rhino 9.0 stable/current NuGet and local Rhino 9 `9.0.26300.09401`), keeping `-p:RhinoTarget=rh9` green in CI.
3. **Python Skill Execution Bridge**: Enable `SkillExecutionMode.Python` skills in `SkillToolRegistry` / `InProcessCadTools` so validated local Python skills run via `RhinoPythonRunner` with `__rhino_doc__` and `__miki_args__`.
4. **Yak Packaging & Local Install Scripts**: Add `scripts/build-yak.ps1` and `scripts/install-local.ps1` for reproducible `.yak` / `.zip` staging.

---

## 2. Out of Scope

- Do NOT build `/sync`, `/drawing`, or `/grasshopper` tool packs (covered in `S2-02`, `S2-03`, `S2-04`).
- Do NOT introduce any `RhinoAIHost` reflection, `_MCPStart`, or GPL dependencies.

---

## 3. Exact Requirements & File Changes

### 3.1 Non-Modal Docked Panel & Mutation-Safe Atomic Undo
- Remove `_runDialog` modal reparenting in `src/MikiRhino.Plugin/UI/MikiRhinoPanel.cs` — `WebView` stays permanently docked inside `MikiRhinoPanel` throughout the entire modeling turn.
- Keep **atomic single-turn `UndoRecord` integrity** without blocking the viewport:
  - Wrap each CAD commit batch (or modifying turn commit phase) using `RhinoTransactionScope` cleanly, AND add a **`DocumentMutationGuard`** (subscribing to `RhinoDoc.AddRhinoObject`, `DeleteRhinoObject`, `ReplaceRhinoObject`, `UndeleteRhinoObject` during active preview/pause windows) in `src/MikiRhino.Host.Abstractions/DocumentMutationGuard.cs` + `RhinoCadHost`:
    - While a turn is waiting for user approval (before clicking Apply), do **NOT** hold an open `UndoRecord` across async user wait if manual edits are allowed; only open `UndoRecord` during synchronous CAD execution (or track an `UnexpectedManualMutation` flag and cleanly abort/require re-preview if the user manually edits objects while a diff preview is pending).
    - Add unit tests in `tests/MikiRhino.Host.Tests/DocumentMutationGuardTests.cs` verifying: (a) programmatic host edits inside `BeginHostMutation()` do not trip the manual-edit guard, (b) external user object edits while preview is pending mark the preview stale and block blind apply until re-evaluated.

### 3.2 Rhino 8.21+ & Rhino 9.0 Package Alignment
- Update `src/MikiRhino.Plugin/MikiRhino.Plugin.csproj`:
  - `rh8` (default): `<PackageReference Include="RhinoCommon" Version="8.21.25188.17001" ExcludeAssets="runtime" NoWarn="NU1701" Condition="'$(RhinoTarget)' == 'rh8'" />`
  - `rh9`: `<PackageReference Include="RhinoCommon" Version="9.0.26300.9401" ExcludeAssets="runtime" Condition="'$(RhinoTarget)' == 'rh9'" />`
- Update `rhino-package/manifest.yml`, `AGENTS.md`, `README.md`, `docs/ARCHITECTURE.md` to state minimum Rhino 8 requirement is **Rhino 8.20+ (.NET 8 default)**.

### 3.3 Python Skill Execution Bridge
- Update `src/MikiRhino.Plugin/UI/SkillToolRegistry.cs` and `src/MikiRhino.Plugin/Host/InProcessCadTools.cs` (plus `RhinoPythonRunner.cs`):
  - Expose validated `SkillExecutionMode.Python` skills (with non-null `ResolvedEntryScriptPath`) as callable tools (or through a safe `run_skill_script` dispatcher) that:
    1. Re-validates the resolved path stays inside the skill's root directory before reading the script.
    2. Injects `__rhino_doc__` (explicit document binding) and `__miki_args__` (JSON-parsed arguments dictionary).
    3. Marks non-`readOnly` Python skills as modifying so `SafetyGate` approval and `RhinoTransactionScope` apply automatically.
  - Add unit tests in `tests/MikiRhino.Host.Tests/PythonSkillDispatchTests.cs` covering path boundary enforcement, `__miki_args__` injection payload formatting, and readOnly vs modifying classification.

### 3.4 Yak Packaging & Local Install Scripts
- Create `scripts/build-yak.ps1`:
  - Parameters: `-RhinoTarget` (`rh8` | `rh9`, default `rh8`), `-YakPath` (optional path to `Yak.exe`), `-OutputDir` (default `artifacts/yak`).
  - Steps: runs `ui` single-file build, `dotnet build src/MikiRhino.Plugin/MikiRhino.Plugin.csproj -c Release -p:RhinoTarget=$RhinoTarget`, stages `.rhp`, managed dependencies (excluding Rhino-provided assemblies), `skills/builtin/`, `LICENSE`, `THIRD-PARTY-NOTICES.YamlDotNet.txt`, and `rhino-package/manifest.yml`, computes SHA-256 checksums, and invokes `Yak.exe build --platform win` when `-YakPath` is provided.
- Create `scripts/install-local.ps1`:
  - Installs/updates a staged build into `%APPDATA%\McNeel\Rhinoceros\packages\` (or local test folder) with SHA-256 verification and clean error diagnostics.

---

## 4. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
All builds (`rh8` and `rh9`) and tests pass with 0 warnings and 0 errors.
