# S14-01 implementation increment 1

Status: source implementation in draft; compilation and functional verification pending. All real Rhino tests PENDING UAT.

Implemented in this increment:
- Extend the existing .miki-rhino/project.json manifest with an optional versioned Brain record. The existing atomic temp-file publication and project.lock protect the entire update; legacy manifest shape is retained when Brain is absent. Keeping entries in a single atomic manifest avoids an inconsistent multi-file write protocol in this increment.
- Explicit project identity and relative .3dm membership, including nested paths; a nearby document is not a member merely because it shares a directory. No cloud/database.
- Revision-checked append-only requirements, assumptions and decisions; stable source IDs; explicit supersession preserves historical entries; conflicting confirmed values are reported. ComputedObservation is reserved and rejected until a verified native readback adapter exists.
- Bounded retrieval: all confirmed requirements/decisions or a budget error, then relevant assumptions ranked deterministically. No file content or chat transcript copied into the store.
- Shared native tools project_brain_initialize, project_brain_add_documents, project_brain_record and project_brain_query; writes use the existing non-Undo explicit approval contract for both Agent and MCP, including YOLO. Do not mark these metadata writes as CAD geometry edits.
- New domain and descriptor tests.

Still required for full S14-01: automatic per-task projection/merge with DocumentConstraintStore and SessionHistoryStore, deterministic conflict/constraint enforcement and revision guard throughout CAD runs, trusted observation ingestion and stale source detection, object scope and richer source references (brief, material, GH), complete cross-process/nested-project concurrency review, known-secret integration, UI and real Rhino restart/cross-file validation, benchmark fixtures, CI and packaging evidence. Current tools require explicit invocation and do not establish automatic memory or regulatory compliance. No new dependencies.
