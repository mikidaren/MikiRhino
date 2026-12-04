# Spec S12-01: Dynamic Grasshopper component registry

**Status:** Draft specification; implementation and verification pending.
**Branch:** `feat/s12-01-dynamic-gh-component-registry`
**Dependencies:** S11-02 integration/rebase required before changes to shared recipe/validator; no dependency on S12-02.

## Objective
Preserve the deterministic 104-component GhComponentCatalog and extend it with optional runtime descriptors of components already installed in GH1. Do not scan directories or load/install third-party assemblies on demand.
## Contracts and scope
- Introduce a pure read-only catalog resolver/snapshot (existing catalog first, dynamic lookup by stable GUID second); descriptor includes GUID, name/nickname/category/subcategory, assembly identity/version, visibility, port stable key/index, name, type, item/list/tree access, optionality and dynamic/unknown status. Use canonical static aliases unchanged; dynamic references must carry GUID plus validated descriptor fingerprint. Reject duplicate or ambiguous names; never guess port types.
- Plugin adapter obtains Grasshopper component-server proxy metadata on the GH UI thread. Discovery is metadata-only and paged; no solution or component constructor in search. Describe may use an already authorized installed proxy to inspect an isolated instance without solving; if constructor authorization cannot be established, return unresolved ports and require explicit approval before instantiation. Never execute unknown plugin code to infer schemas. Bound inventory, page size (default 20, max 100), request time and output bytes. Invalidate snapshot on host/component-library identity change.
- Extend GhGraphRecipe/GhRecipeValidator/GhGraphCompiler and existing GhRecipeSchemas consistently; inject resolver, no second compiler. Validate GUID, exact installed assembly/version or explicit compatibility rule, ports/types/access and fingerprint at compile and again immediately before live mutation. Variable ports require a concrete inspected signature; unknown types fail closed unless explicitly compatible via an existing conversion. Missing optional dependency gives actionable diagnostic, static graphs continue unchanged. Third-party .ghx creation must use actual host serialization where required; no fake generic archive if it loses component state.
- Read-only tools: gh_search_components(query, category?, limit?, cursor?), gh_describe_component(guid), gh_list_installed_plugins, gh_validate_dependencies(recipe or dependency list). Register through existing definitions/adapter and MCP, do not inject full inventory into prompts. Localized diagnostic codes: missing_plugin, ambiguous_component, unsupported_port, stale_catalog, unapproved_component.
- Verify optional Ladybug/Honeybee/Kangaroo/Karamba3D/LunchBox/Pufferfish only if actually installed; do not promise their availability or interoperability.
## Tests and acceptance
Unit: deterministic ranking/paging, collisions, cap, absent host, version drift, unknown/dynamic ports, static 104 catalog regression, resolver parity across validator/compiler. Simulated host: constructor never called by search; unavailable plugin fails before mutation; changed catalog invalidates plan. Live: native graph and installed third-party graph resolve, compile, wire, solve and read back with same GH document identity on both host versions; missing plugin preserves existing document. Record assembly versions and actual component GUIDs; uninstalled products individually NOT INSTALLED, unrun host PENDING UAT.

## Shared gates
- Preserve existing default YOLO, Magpie auto-connect, one-button toolbar, Apple Liquid Glass and English/zh-CN parity. Use the existing native tool registry for both built-in Agent and authenticated external MCP. No Python workaround, mandatory external dependency, cloud service or RhinoAI runtime coupling.
- Preserve design-basis/plan recording, explicit Rhino document serial and GH document identity, revision checks, approval boundaries, synchronous transaction/undo and fresh readback. No undo record across LLM waits. No unauthorized external network or plugin execution.
- Pure domain logic stays net8.0, SDK-dependent code only in Plugin. Read AGENTS.md and legacy-invariants before coding. Do not change unrelated files, weaken assertions or suppress warnings.
- Recheck origin/main and S11-02 before implementation. Baseline inspected: c595511e1c6960d1d3ba5bdd1e28b17f9bb47925. S11-02 head 9b61a0eb36b03a1020bbb88562faee61dd578aad is five commits ahead; it already changes GH recipe/validator, bake and parametric skill adapters and native render/road/tower files. Do not duplicate these. Never merge main automatically.
- Required: dotnet restore; Release builds and tests for rh8 and rh9 on Ubuntu and Windows; npm ci/typecheck/test/build; gzip <70 KB; scripts/test-packaging.ps1; existing offline benchmarks. Record exact commands, test counts, warnings/errors, diff and CI run URLs. Separate offline replay, simulated host, Live BYOK and real Rhino 8.30/9.0 UAT; unrun live tests are PENDING UAT. Code and verification are required before the draft PR can be marked ready.


**Tracking:** #73
**Integration gate:** S11-02 must be integrated before shared validator changes.
