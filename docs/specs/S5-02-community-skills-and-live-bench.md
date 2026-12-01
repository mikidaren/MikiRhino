# Spec S5-02: Community Miki Skills Example Pack & Live BYOK Benchmark Runner

**Status**: Ready for ChatGPT Cloud (Sprint 5 — Wave 1, parallel with `S5-01`)  
**Dependencies**: Milestone 4 merged on `main`  
**Target PR Scope**: `skills/examples/`, `tests/MikiRhino.Skills.Tests/ExampleSkillsValidationTests.cs`, `src/MikiRhino.Benchmarks/` (add `--live` BYOK runner mode), `tests/MikiRhino.Benchmarks.Tests/LiveBenchmarkCliTests.cs`.

---

## 1. Objective

1. Ship a rich, copy-ready **Community Example Skill Pack (`skills/examples/`)** demonstrating all 3 `SkillExecutionMode` capabilities (`prompt`, `python`, `grasshopper`) so users and firms can immediately see how **Miki Skills** replaces proprietary "Jigs".
2. Upgrade `src/MikiRhino.Benchmarks` with a real **`--live` BYOK Benchmark Mode** (reading credentials strictly from an environment variable, never CLI args) so any user or reviewer can run reproducible head-to-head **MikiRhino vs. Reer AI** benchmarks across OpenAI, Anthropic, Gemini, or Magpie endpoints.

---

## 2. Out of Scope

- Do NOT modify `MikiRhino.Plugin`, `MikiRhino.Core`, `MikiRhino.Providers`, or `ui/`.
- Do NOT put real API keys or live paid-API calls into automated CI tests (CI tests for `--live` MUST use a local loopback mock HTTP server).

---

## 3. Exact File Layout & Requirements

### 3.1 Community Example Skill Pack (`skills/examples/`)
Create 3 complete, MIT-licensed architectural example skills:
1. `skills/examples/daylight-courtyard-check/SKILL.md` (`executionMode: prompt`, `slashCommand: /daylight-courtyard`, `readOnly: true`):
   - Guides daylight factor / courtyard height-to-width ratio (`H/W`) & facade WWR checks using MikiRhino's deterministic `sync_compute_wwr` and `openbim_inspect` tools.
2. `skills/examples/facade-louvers/SKILL.md` + `skills/examples/facade-louvers/scripts/generate_louvers.py` (`executionMode: python`, `slashCommand: /facade-louvers`, `readOnly: false`):
   - Generates exact NURBS/Extrusion vertical or horizontal shading louvers using `__rhino_doc__` and `__miki_args__` (`bayWidthM`, `bayHeightM`, `louverCount`, `finDepthM`, `layerName`).
   - Strictly adheres to `AGENTS.md`: uses `__rhino_doc__` explicitly, NEVER accesses `scriptcontext.doc` or `rhinoscriptsyntax`, validates positive dimensions against document tolerance.
3. `skills/examples/pavilion-canopy/SKILL.md` + `skills/examples/pavilion-canopy/pavilion-canopy.ghx` (`executionMode: grasshopper`, `slashCommand: /pavilion-canopy`, `readOnly: false`):
   - Valid `.ghx` XML definition exposing named sliders (`span_m`, `height_m`, `rib_count`) compatible with `GhxGraphParser` and `GhSkillParameterBinder`.

Add **`tests/MikiRhino.Skills.Tests/ExampleSkillsValidationTests.cs`**:
- Loads all 3 example skills via `SkillLoader` + `SkillValidator` and asserts zero validation errors.
- Verifies `generate_louvers.py` references `__rhino_doc__` & `__miki_args__` and contains zero occurrences of `scriptcontext`.
- Parses `pavilion-canopy.ghx` with `GhxGraphParser` and binds sample arguments via `GhSkillParameterBinder` (validating bounds enforcement!).

### 3.2 Live BYOK Benchmark Mode (`src/MikiRhino.Benchmarks`)
- Extend `src/MikiRhino.Benchmarks/Program.cs` & `BenchmarkRunner.cs` to support:
  ```text
  --live --provider <OpenAiCompatible|Anthropic|Gemini|MagpieGateway> --base-url <url> --model <id> --api-key-env <ENV_VAR> [--out <dir>] [--case <id>]
  ```
- **Security & Honesty Requirements**:
  - Reads the API key ONLY from `Environment.GetEnvironmentVariable(apiKeyEnv)` (throws clear error if env var is missing when remote HTTPS endpoint is used; validates endpoint via `EndpointValidator`).
  - Reuses the 6 frozen AEC benchmark scenarios via `ModelProviderRouter` + `ModelingSession` + `ModelingRunMeter`.
  - Emits `"mode": "live-byok"` (keeping `"mode": "offline-replay"` for `--offline`) in JSON + Markdown scorecards (`ProviderKind`, `ModelId`, `Passed`, `TotalCases`, `InputTokens`, `OutputTokens`, `CachedInputTokens`, `CallsWithUsage`, `CallsWithoutUsage`, `WallTimeMs` — **NEVER prompts, tool args, or API keys**).
- Add **`tests/MikiRhino.Benchmarks.Tests/LiveBenchmarkCliTests.cs`**:
  - Spins up a local loopback `HttpListener` / `TcpListener` mock OpenAI-compatible server, sets a temporary in-process env var, runs the `--live` CLI runner end-to-end against it, and verifies the generated JSON & Markdown scorecards report `"mode": "live-byok"`, expected token counts, and zero leaked secrets.

---

## 4. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
dotnet run --project src/MikiRhino.Benchmarks -c Release -- --offline
```
Zero warnings, zero errors, all unit tests + offline benchmark pass cleanly.
