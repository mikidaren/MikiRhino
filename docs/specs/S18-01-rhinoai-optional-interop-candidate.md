# Candidate Spec S18-01: Optional public RhinoAI interoperability
**Status:** Backlog only; do not implement in Sprint 12–14. Requires separate owner approval and review of the current upstream commit.
- Preserve independent MikiRhino Agent/Magpie/native tool registry, existing auth and explicit document binding. No references to internal RhinoAI assemblies or MCPStart dependency. Capability adapter over documented public MCP only, opt-in and loopback; no automatic process launch or write forwarding.
- Discover supported protocol/version/tool schemas and clearly report missing or incompatible tools. Namespace GH1/GH2; validate data-tree semantics through fixtures, not guessed port mapping. Keep host SDK adapter boundaries.
- Route by explicit instance, persistent document identity, current runtime serial and revision; reject stale/mismatched targets. Distinguish process discovery from liveness. No additional mandatory packages/database.
- Acceptance: Rhino8/9 and GH1; GH2 only when supported by actual host; concurrent instances and docs; stale-target rejection, auth/consent, native Undo, Magpie regression, macOS separately gated; no runtime claims before real UAT. Public APIs and licensing must be re-audited at implementation.
- Reference: [2026-12-04 upstream audit](../reference/RHINOAI-INTEROP-AUDIT-20261204.md).
