# Spec S13-01: Persistent Miki LiveModel

**Status:** Draft specification; implementation and verification pending.
**Branch:** `feat/s13-01-persistent-live-model`
**Dependencies:** S11-02 (native bake and detailed tower), S12-02 (safe incremental edits); use S12-01 resolver when third-party dependencies are needed.

## Objective
Make GH/native-generated architectural objects persistent, editable and deterministically regenerable without any model call.
## Contracts and scope
- Reuse GhGraphRecipe, existing GH parameter controls, parametric skill/bake contracts and native Rhino object identity. Versioned LiveModel record includes stable model UUID, recipe/source and hash, parameter IDs/types/ranges/units/default/current, model revision, output role/key -> Rhino GUID mapping, source dependencies, last geometry/attribute fingerprints and owning persistent document identity. Keep runtime serial distinct from persistent identity; handle Save As/copy without cross-file writes.
- Persist validated manifest and necessary reproducible recipe in native .3dm document metadata using bounded versioned encoding; relative external resource references with hashes only when unavoidable. Atomic updates use existing document transaction and readback; no absolute credential paths. Restore on document reopen or selection; missing source, incompatible versions, duplicate IDs or manual geometry edits produce actionable read-only conflict states, never silent overwrite.
- Select linked geometry to reopen existing control deck. Native parameter edit validates finite ranges, units, design constraints, recipe/dependency revisions and output signatures; deterministic engine evaluates and updates only changed owned output roles, preserving GUID by replace-in-place where supported and reporting replacements explicitly. Preserve unrelated objects and manual attributes; conflict options keep edits, detach or explicitly rebuild. All changes support native Undo and verified restore of metadata + geometry. Detach removes association only; never deletes geometry by default.
- Expose proposed native inspect/edit/detach/restore operations through shared tool registry and panel controls, without LLM calls for parameter edits. Reuse existing UI, no dedicated chat round trip.
## Tests and acceptance
Version serialization/migration, range/unit errors, output role mapping, deterministic plan, stale revisions, missing resources, Save As isolation, manual edit conflict, transaction failure and Undo. Simulated provider must observe zero model calls during edit. Live: twisted Marilyn Monroe tower (after S11-02), adaptive facade, bamboo pavilion, multi-storey residential massing; save/close/reopen .3dm, select linked geometry, change floor count/height/twist/grid as applicable, confirm geometry validity/metrics, unaffected-object identity, Undo/restore and zero additional LLM requests. Include actual file/host evidence and no claim of real-time behavior until UAT.

## Shared gates
- Preserve existing default YOLO, Magpie auto-connect, one-button toolbar, Apple Liquid Glass and English/zh-CN parity. Use the existing native tool registry for both built-in Agent and authenticated external MCP. No Python workaround, mandatory external dependency, cloud service or RhinoAI runtime coupling.
- Preserve design-basis/plan recording, explicit Rhino document serial and GH document identity, revision checks, approval boundaries, synchronous transaction/undo and fresh readback. No undo record across LLM waits. No unauthorized external network or plugin execution.
- Pure domain logic stays net8.0, SDK-dependent code only in Plugin. Read AGENTS.md and legacy-invariants before coding. Do not change unrelated files, weaken assertions or suppress warnings.
- Recheck origin/main and S11-02 before implementation. Baseline inspected: c595511e1c6960d1d3ba5bdd1e28b17f9bb47925. S11-02 head 9b61a0eb36b03a1020bbb88562faee61dd578aad is five commits ahead; it already changes GH recipe/validator, bake and parametric skill adapters and native render/road/tower files. Do not duplicate these. Never merge main automatically.
- Required: dotnet restore; Release builds and tests for rh8 and rh9 on Ubuntu and Windows; npm ci/typecheck/test/build; gzip <70 KB; scripts/test-packaging.ps1; existing offline benchmarks. Record exact commands, test counts, warnings/errors, diff and CI run URLs. Separate offline replay, simulated host, Live BYOK and real Rhino 8.30/9.0 UAT; unrun live tests are PENDING UAT. Code and verification are required before the draft PR can be marked ready.


**Tracking:** #75
**Integration gate:** Blocked on S11-02 and #74; #73 for optional dynamic plugins.
