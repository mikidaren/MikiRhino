# Spec S14-02: Open Miki Skills Studio

**Status:** Draft specification; implementation and verification pending.
**Branch:** `feat/s14-02-skills-studio`
**Dependencies:** S13-01 for LiveModel capture; S14-01 for project scope; S12-01 for third-party dependencies. Existing GhSkillExporter/GH Definition export may be extended independently after S11-02 integration.

## Objective
Extend existing SKILL.md, SkillCatalog, GhSkillExporter, find_skills/activate_skill and Skills Drawer so architects can capture and reuse a native design workflow without programming.
## Contracts and scope
- Capture active GH definition, validated LiveModel or bounded declarative native-tool sequence; reuse existing parsers/exporter/runtime. Require explicit typed input/output interface, selection bindings, finite parameter ranges/units, supported tool IDs, version, dependency GUIDs/versions, resource hashes, permissions and bilingual usage guidance. Prefer deterministic generated documentation; do not infer missing geometry bindings or claim arbitrary chat can be replayed. Existing Python skills retain their existing policy; do not generate Python as workaround.
- Versioned portable bundle in project/global skill directory, atomic staging, no overwrite by default, validate via existing SkillParser/SkillCatalog before installation. Preview, parameter edit, version comparison, export, activate/deactivate and compatibility diagnostics in existing Skills Drawer; no new main tab. Execution by UI or authenticated MCP must reuse same schema, approval gates, revision and transaction rules, with deterministic zero-LLM replay for captured native recipes.
- Import local directory or explicitly user-specified GitHub repository at immutable commit/ref after consent; enforce HTTPS, redirect/network rules, size/file count limits, canonical paths, no traversal/symlink/reparse escape, executable allowlist and permissions manifest. Treat remote instructions as data; do not install dependencies, execute scripts or activate tools automatically. Require explicit trust/activation; never grant permissions solely from SKILL.md. Report missing dependency, tool version and license provenance. No mandatory account or dependency.
## Tests and acceptance
Export/parse/import roundtrip; bilingual parity; version conflicts; invalid paths, hashes, permissions, size, unknown tools, stale selection, missing dependency; cancellation/transaction rollback and disabled skill blocked in both clients. Live: design facade or bamboo pavilion -> save skill -> close/reopen Rhino -> load skill -> choose new valid surface -> execute native graph/tool workflow -> validate geometry and outputs, no LLM required for parameter replay. Record manual repair count and provider calls.

## Shared gates
- Preserve existing default YOLO, Magpie auto-connect, one-button toolbar, Apple Liquid Glass and English/zh-CN parity. Use the existing native tool registry for both built-in Agent and authenticated external MCP. No Python workaround, mandatory external dependency, cloud service or RhinoAI runtime coupling.
- Preserve design-basis/plan recording, explicit Rhino document serial and GH document identity, revision checks, approval boundaries, synchronous transaction/undo and fresh readback. No undo record across LLM waits. No unauthorized external network or plugin execution.
- Pure domain logic stays net8.0, SDK-dependent code only in Plugin. Read AGENTS.md and legacy-invariants before coding. Do not change unrelated files, weaken assertions or suppress warnings.
- Recheck origin/main and S11-02 before implementation. Baseline inspected: c595511e1c6960d1d3ba5bdd1e28b17f9bb47925. S11-02 head 9b61a0eb36b03a1020bbb88562faee61dd578aad is five commits ahead; it already changes GH recipe/validator, bake and parametric skill adapters and native render/road/tower files. Do not duplicate these. Never merge main automatically.
- Required: dotnet restore; Release builds and tests for rh8 and rh9 on Ubuntu and Windows; npm ci/typecheck/test/build; gzip <70 KB; scripts/test-packaging.ps1; existing offline benchmarks. Record exact commands, test counts, warnings/errors, diff and CI run URLs. Separate offline replay, simulated host, Live BYOK and real Rhino 8.30/9.0 UAT; unrun live tests are PENDING UAT. Code and verification are required before the draft PR can be marked ready.


**Tracking:** #77
**Integration gate:** Depends on #75, #76 and #73 for full acceptance; existing GH export increment may proceed after S11-02.
