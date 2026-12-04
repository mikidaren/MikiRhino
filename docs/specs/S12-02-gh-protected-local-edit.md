# Spec S12-02: Protected incremental Grasshopper edits

**Status:** Draft specification; implementation and verification pending.
**Branch:** `feat/s12-02-gh-protected-local-edit`
**Dependencies:** S11-02 integration/rebase; S12-01 optional for third-party descriptor resolution; coordinate shared validator/adapter changes and land S12-01 first if required.

## Objective
Extend existing GH Workbench, GhPatchPlan, graph operations, revision input and GrasshopperGraphCheckpoint to allow surgical edits without rebuilding a canvas.
## Contracts and scope
- Persist document-scoped protection records with stable protection ID, selected component instance GUIDs (group/region expanded to membership at creation), reason, revision and optional display bounds. Protection is explicit and remains effective across AI turns. A group/region changes membership only by user-authorized refresh. Provide list/add/remove through existing Workbench and typed registry; removing protection requires explicit user action, even in YOLO.
- Extend existing gh_patch_graph with expected document ID/revision, optional edit scope, and dry-run impact summary. Analyze added/removed nodes, sources, destinations, downstream solve dependencies and affected layout. Distinguish structural writes from downstream recomputation; reject changes that alter protected input/output wires, GUIDs, persistent parameters, state, bounds or group membership. If downstream results in a protected region would change, report before write and require explicit scope decision; do not claim output unchanged merely because node metadata is unchanged.
- Operate only on targeted native instances, preserve unmodified serialized object state, wiring order, user layout and manual edits. Use existing incremental Graph Operations and Checkpoint, never whole-canvas rebuild as successful patch. Apply on host UI thread under fresh revision guard; capture exact pre-state; solve once and compare fingerprints, graph diagnostics and geometry validity; bounded repair (max two attempted repair patches, each independently validated). On failure/cancel/stale revision rollback exact pre-state, verify restoration, report explicit rollback failure if impossible. Never undo external edits blindly.
- Component/region/task audit record: operation ID, doc/revisions, affected GUIDs, protected fingerprint before/after, solve diagnostics, outcome and rollback status; no secrets or prompt content. No new main panel; reuse GH Workbench selection and diagnostic surfaces.
## Tests and acceptance
Pure: scope expansion, crossing wires, protected-state diff, stale revision, unrelated layout invariance, bounded repairs. Simulated host: injected mutation/solve failure, cancellation, external edit, checkpoint restore, protected fingerprint parity. UAT: complex existing GH definition with manual sliders, groups, optional third-party components; edit only designated region; compare pre/post archives semantically (GUIDs, params, ordered wires, bounds, group membership). Native Undo/redo and failed patch restoration independently verified in rh8/rh9.

## Shared gates
- Preserve existing default YOLO, Magpie auto-connect, one-button toolbar, Apple Liquid Glass and English/zh-CN parity. Use the existing native tool registry for both built-in Agent and authenticated external MCP. No Python workaround, mandatory external dependency, cloud service or RhinoAI runtime coupling.
- Preserve design-basis/plan recording, explicit Rhino document serial and GH document identity, revision checks, approval boundaries, synchronous transaction/undo and fresh readback. No undo record across LLM waits. No unauthorized external network or plugin execution.
- Pure domain logic stays net8.0, SDK-dependent code only in Plugin. Read AGENTS.md and legacy-invariants before coding. Do not change unrelated files, weaken assertions or suppress warnings.
- Recheck origin/main and S11-02 before implementation. Baseline inspected: c595511e1c6960d1d3ba5bdd1e28b17f9bb47925. S11-02 head 9b61a0eb36b03a1020bbb88562faee61dd578aad is five commits ahead; it already changes GH recipe/validator, bake and parametric skill adapters and native render/road/tower files. Do not duplicate these. Never merge main automatically.
- Required: dotnet restore; Release builds and tests for rh8 and rh9 on Ubuntu and Windows; npm ci/typecheck/test/build; gzip <70 KB; scripts/test-packaging.ps1; existing offline benchmarks. Record exact commands, test counts, warnings/errors, diff and CI run URLs. Separate offline replay, simulated host, Live BYOK and real Rhino 8.30/9.0 UAT; unrun live tests are PENDING UAT. Code and verification are required before the draft PR can be marked ready.


**Tracking:** #74
**Integration gate:** S11-02 integration; coordinate #73 shared adapters, and depend on #73 when editing dynamic components.
