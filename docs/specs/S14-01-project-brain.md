# Spec S14-01: Local-first Miki Project Brain

**Status:** Draft specification; implementation and verification pending.
**Branch:** `feat/s14-01-project-brain`
**Dependencies:** Independent of S12/S13 implementation; integrate with existing ProjectManifestStore, DocumentConstraintStore and SessionHistoryStore. Coordinate S14-02 project skills path.

## Objective
Extend project storage across sessions and Rhino files without cloud accounts, database or unbounded conversation injection.
## Contracts and scope
- Extend existing ProjectManifestStore and per-document constraints/history; establish explicit project ID and chosen canonical root. Never infer unrelated documents share a project merely from filename. Support .miki-rhino/project.json, brief.md, constraints.json, decisions.jsonl, materials.json, references/, versions/, skills/; maintain compatibility with existing manifest formats; read-only migrate/preview before atomic write.
- Define stable entry ID, kind (user requirement / AI assumption / confirmed decision / computed observation), source reference, scope (project/document/object), revision, units, timestamp, status and supersedes link. Only explicit user confirmation promotes assumptions; computed results carry tool/source revision and become stale on source change. Conflicts retain both versions and block silent overwrite of confirmed constraints; resolution requires explicit choice. No raw credentials, prompts or unbounded transcripts.
- Deterministic retrieval by task terms, scope, recency and constraint priority, bounded top-k and byte budget; always include applicable hard constraints, or return a typed budget/conflict error rather than dropping them. Treat references and skill contents as untrusted data. Provide source IDs to Agent and external MCP via existing registry. Bind retrieval to active project/document and provider privacy boundary.
- Reuse existing atomic path and locking helpers; reject traversal, symlink/reparse escape, invalid schema, file-size cap and stale revision. Versioned append/replace with recoverable journal and concurrency control, no silent partial update. Keep minimal existing constraint pinboard/project surfaces.
## Tests and acceptance
Serialization, legacy compatibility, source/units, scope isolation, conflict, stale observation, deterministic retrieval/budget, concurrent writes, path escape, corrupt file and interrupted write. Simulated host: cross-file/restart restored constraints, no data from neighboring project. UAT: set height limit, floor height, FAR, material in file A, restart Rhino, open related file B, query and verify inherited confirmed constraints using native audit; conflict is explicit; actual computed results retain revision. Hong Kong public housing fixture uses provided site data and units with provenance, no assumed regulatory compliance.

## Shared gates
- Preserve existing default YOLO, Magpie auto-connect, one-button toolbar, Apple Liquid Glass and English/zh-CN parity. Use the existing native tool registry for both built-in Agent and authenticated external MCP. No Python workaround, mandatory external dependency, cloud service or RhinoAI runtime coupling.
- Preserve design-basis/plan recording, explicit Rhino document serial and GH document identity, revision checks, approval boundaries, synchronous transaction/undo and fresh readback. No undo record across LLM waits. No unauthorized external network or plugin execution.
- Pure domain logic stays net8.0, SDK-dependent code only in Plugin. Read AGENTS.md and legacy-invariants before coding. Do not change unrelated files, weaken assertions or suppress warnings.
- Recheck origin/main and S11-02 before implementation. Baseline inspected: c595511e1c6960d1d3ba5bdd1e28b17f9bb47925. S11-02 head 9b61a0eb36b03a1020bbb88562faee61dd578aad is five commits ahead; it already changes GH recipe/validator, bake and parametric skill adapters and native render/road/tower files. Do not duplicate these. Never merge main automatically.
- Required: dotnet restore; Release builds and tests for rh8 and rh9 on Ubuntu and Windows; npm ci/typecheck/test/build; gzip <70 KB; scripts/test-packaging.ps1; existing offline benchmarks. Record exact commands, test counts, warnings/errors, diff and CI run URLs. Separate offline replay, simulated host, Live BYOK and real Rhino 8.30/9.0 UAT; unrun live tests are PENDING UAT. Code and verification are required before the draft PR can be marked ready.


**Tracking:** #76
**Integration gate:** Independent; coordinate project skill scope with #77.
