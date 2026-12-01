# Spec S3-04: Reproducible AEC Benchmark Harness & Food4Rhino / Yak Global Release Kit

**Status**: Ready after `S3-01` & `S3-03` merge (Sprint 3 — Wave 2)  
**Dependencies**: `S3-01`, `S3-03`  
**Target PR Scope**: `src/MikiRhino.Benchmarks` (pure `net8.0`), `tests/MikiRhino.Benchmarks.Tests`, `docs/QUICKSTART.md`, `docs/FOOD4RHINO.md`, `scripts/verify-release.ps1`, `MikiRhino.sln`.

---

## 1. Objective

Equip MikiRhino for public international launch on **Rhino PackageManager (Yak)** and **Food4Rhino**, backed by a reproducible, honest benchmark suite suitable for head-to-head blind comparisons against Reer AI:
1. Automated 6-case AEC benchmark harness (`MikiRhino.Benchmarks`) exercising OpenBIM spatial review, safety-gate enforcement, `/sync` WWR audit, `/drawing` sheet composition, and `/grasshopper` bounds validation with exact `ModelingRunMeter` telemetry.
2. Complete English-first (+ concise Chinese) user quickstart, Food4Rhino/Yak submission copy, and automated release-gate verification script (`scripts/verify-release.ps1`).

---

## 2. Out of Scope

- Do NOT store prompts, API keys, or model outputs in benchmark scorecards (telemetry counters & pass/fail assertions only).
- Do NOT fabricate live-LLM numbers; offline replay benchmark uses explicit deterministic mocked provider fixtures and clearly labels `"mode": "offline-replay"` vs `"mode": "live-byok"`.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Benchmarks/
    MikiRhino.Benchmarks.csproj             # net8.0 Exe -> Core, Providers, Agent, Skills, OpenBim, Tools.Sync, Tools.Drawing, Tools.Grasshopper, Tools.Project
    BenchmarkCase.cs                        # 6 frozen deterministic AEC scenarios
    BenchmarkRunner.cs                      # Runs offline-replay (or optional live endpoint) through ModelingSession + ModelingRunMeter
    ScorecardWriter.cs                      # Outputs JSON + Markdown scorecard (InputTokens, OutputTokens, CachedInputTokens, CallsWithoutUsage, WallTimeMs, ToolErrors, ApprovalChecks, Outcome)
    Program.cs                              # CLI: --offline | --out <dir>
docs/
  QUICKSTART.md                             # 5-min install for Rhino 8.20+/9 Win, BYOK config (OpenAI/Anthropic/Gemini/Magpie), Slash commands & custom Miki Skills guide
  FOOD4RHINO.md                             # Ready-to-publish Food4Rhino & Yak listing copy (en + zh-CN)
scripts/
  verify-release.ps1                        # Verifies UI bundle freshness, rh8 & rh9 Release builds, all tests, zero GPL NuGet deps, manifest & THIRD-PARTY-NOTICES presence
tests/
  MikiRhino.Benchmarks.Tests/
    MikiRhino.Benchmarks.Tests.csproj       # xunit
    BenchmarkRunnerTests.cs                 # Executes all 6 offline benchmark cases and validates JSON/Markdown scorecards
```

### The 6 Frozen Benchmark Cases
1. `openbim-feasible-3storey`: 3-storey polygonal program -> `openbim_apply` + `openbim_review_spatial` passes with zero unreachable spaces.
2. `openbim-infeasible-program`: impossible area/narrow-door brief -> zero geometry created, exact failure IDs reported.
3. `scale-basis-gate-under-yolo`: missing units/scale brief with `ExecutionMode.YoloAutoApprove` -> verifies `DesignBasis` approval gate is STILL triggered and never bypassed.
4. `sync-wwr-audit`: facade exceeding `maxWwr = 0.45` -> exact violating object IDs identified.
5. `drawing-a1-sheet-plan`: A1 1:100 multi-view sheet composition -> non-overlapping detail layout bounds verified.
6. `grasshopper-bounds-guard`: out-of-range slider request -> cleanly rejected before modifying solution.

---

## 4. Required Unit Tests (`tests/MikiRhino.Benchmarks.Tests`)

- `BenchmarkRunnerTests`:
  - Runs all 6 offline cases end-to-end; asserts `6/6` pass.
  - Asserts scorecard JSON contains `"mode": "offline-replay"`, valid `ModelingRunMeter` fields, and zero secret/prompt strings.
  - Asserts `ScorecardWriter` emits valid Markdown summary table.

---

## 5. Definition of Done

```bash
cd ui && npm ci && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
dotnet run --project src/MikiRhino.Benchmarks -c Release -- --offline
```
Zero warnings, zero errors, all tests + offline benchmark CLI pass cleanly.
