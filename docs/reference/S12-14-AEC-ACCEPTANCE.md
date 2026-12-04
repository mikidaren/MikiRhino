# Sprint 12–14 flagship AEC acceptance plan
**Status:** Protocol only. No cases executed and no benchmark score claimed. Extend existing MikiRhino.Benchmarks/ScorecardWriter; preserve old cases. No invented geometry measurements or token estimates.

| Case | Fixture and sequence | Required native readback | Real host |
|---|---|---|---|
| Marilyn Monroe tower | S11-02 detailed tower -> persist LiveModel -> save/close/reopen -> edit floors, twist, height, facade grid | linked geometry IDs/roles; Brep validity and solid closure where required; actual dimensions; untouched object fingerprint; undo metadata/geometry; no extra LLM requests | PENDING UAT |
| Bamboo pavilion | GH definition -> solve -> export skill -> reopen -> apply on new inputs | graph IDs, types, valid geometry, portable skill/dependency manifest, no Python bypass | PENDING UAT |
| Hong Kong public housing | verified site fixture -> project constraints -> cross-file native audit | source, units, FAR/height calculated, constraint source IDs and conflicts; no implied statutory approval | PENDING UAT |
| Complex existing GH | manual nodes/groups + installed third-party fixture -> protect region -> surgical patch -> forced failure | exact semantic before/after protection fingerprints, wires, params, layout, solve diagnostics, rollback and original IDs | PENDING UAT |
| Cross-session design | file A confirmed requirements + parameter model -> restart -> file B in same project -> edit/verify | project/document isolation, provenance, conflict handling, deterministic parameter edit | PENDING UAT |

## Four evidence classes
- Unit: pure C# tests on both CI OSes; deterministic assertions.
- Simulated host / offline-replay: explicit mock fixture; never mark as live host.
- Live BYOK: actual provider and metering; does not establish real Rhino unless separately recorded.
- Real Rhino UAT: disposable copied .3dm/.gh fixtures; Rhino 8.30 and Rhino 9.0 separately; real version, runtime, plugin SHA, actual doc serial, hashes, log, observed geometry/readback, screenshots where relevant, exit status, elapsed time and operator/environment. Keep outputs outside source tree. Do not mark PASS if not observed.

## Metrics
Native tool use rate = native modeling dispatches / all modeling dispatches (exclude chat/read-only, report denominator; require zero Python fallback in flagship native tasks). Record geometry validity and target dimensions, solve status, editable parameters tested/expected, manual repairs, wall and tool time, provider model calls and actual reported tokens (null when absent), undo/rollback success, document and protection fingerprints. Store counters and sanitized diagnostics; never persist provider secrets or prompt bodies. Parameter-only edit must observe zero additional model calls.

## Execution gate
Implement fixture files, host automation and corresponding automated tests within owning feature PRs. Each run records exact commit, Rhino version, installed GH plugin GUID/version, project/fixture hash and tool registry version. Uninstalled optional plugin = NOT INSTALLED, not PASS. Unrun real host = PENDING UAT. No new cases counted as implemented until fixture and assertions actually exist.
