# Legacy Engineering Invariants (Offline Reference)

This document captures the battle-tested invariants from `mikidaren/Miki-Rhino` (v0.1.1) and `mikidaren/Magpie-Rhino` (v0.4.1+). Cloud contributors (ChatGPT Codex) must preserve every invariant below when implementing Sprint 1+ specs.

---

## 1. Exact-Geometry Modeling Rules

1. **Default Representation**: Prefer NURBS-compatible construction curves, analytic curves/surfaces (lines, arcs, planes, revolved surfaces), and native `Extrusion` or closed `Brep` solids for volumetric parts.
2. **Mesh / SubD Policy**: Only create `Mesh` or `SubD` deliverables when explicitly requested by the user. Existing imported meshes may participate in inspection and measurement.
3. **Tolerance & Units**:
   - Compare the smallest requested geometric feature against the active document's absolute tolerance before construction.
   - NEVER silently convert document units or confuse metres with millimetres. Obtain explicit user approval before modifying document units or tolerance.
4. **In-Place Updates & Reuse**: Track object IDs of parts being edited; prefer updating affected parts in place and sharing block/instance definitions for repeated details.
5. **Mandatory Readback**: Never claim geometry was built or modified until tool readback confirms curve closure, surface boundaries, Brep validity, solid closure, and target dimensions/volumes.

---

## 2. `ProjectWorkflow` State Machine Invariants

1. **Basis Approval Gate (Execution-Mode Aware)**:
   - Architectural modeling requires an explicit design basis (`set_design_basis`) and plan (`update_project_plan`).
   - When dimensions, scale, or program assumptions are proposed, the exact scale/basis note MUST pass the active safety gate and be recorded via `RecordBasisApproval(note)` (`IsBasisApproved(note)`).
   - **CRITICAL**: Under S11-01, default YOLO may automatically approve the recorded design basis and atomic Undo-protected CAD edits. Manual mode still requires explicit approval. Neither mode may bypass document identity, basis/plan recording, transaction validation or fresh readback; external endpoint switches and non-Undo destructive file operations retain explicit consent. Unrelated `ask_user` answers never approve a basis.
2. **Unit Change Invalidation**:
   - If active document units change between runs (`units != basisUnits`), invalidate `BasisConfirmed = false`, clear `approvedBasis`, and reset workflow steps back to `pending`.
   - `ReferenceInput.InUnits(units)` must clear stale `Width` values if the reference's recorded units differ from current document units.
3. **Modifying vs Read-Only Tool Classification**:
   - Read-only tools and pure camera/inspection tools (`get_viewport_image`, `zoom_to_layer`, `zoom_to_object`, `set_camera`, `openbim_export_ifc`, etc.) do NOT count as modifying geometry.
   - Any modifying tool execution sets `hasFreshReadback = false`.
   - `hasFreshReadback` becomes `true` ONLY after a successful fresh inspection readback (`get_context`, `list_objects`, `openbim_inspect`, `inspect_geometry`).
4. **Tracked Failure Resolution**:
   - Failed modifying operations receive a deterministic ID (`op-<n>`) and are added to an unresolved `failures` set.
   - Resolving a failure requires: (a) a valid existing `failureId`, (b) a subsequent `correctiveOperationId`, (c) a subsequent `readbackOperationId`, and (d) a non-whitespace `verification` summary.

---

## 3. `ModelingRunMeter` & `ChatUsage` Invariants

1. **Privacy Boundary**: `ModelingRunMeter` stores **counters and timings only** — NEVER prompts, tool arguments, API keys, or model output text.
2. **Unknown Usage Stays Unknown**: If a provider omits usage metadata on a call, increment `CallsWithoutUsage` (`ModelCalls - CallsWithUsage`); do NOT fabricate or estimate token counts as observed provider usage.
3. **Tracked Metrics**:
   - `ModelCalls`, `ModelResponses`, `CallsWithUsage`, `CallsWithCacheUsage`
   - `InputTokens`, `OutputTokens`, `CachedInputTokens` (nullable until observed, overflow-safe)
   - `MessageJsonBytes`, `ToolSchemaJsonBytes`
   - `WallTimeMs`, `ModelTimeMs`, `MeteringTimeMs`, `FirstTextMs`
   - `ToolDispatches`, `ToolErrors`, `UserQuestions`, `ApprovalChecks`, `DeclinedApprovals`, `ContinuationReminders`, `RepairReminders`, `Outcome`

---

## 4. `ModelingContextProjection` (Context Compaction) Invariants

1. **Lossless Decision Trail**: NEVER drop or summarize away tool results, error diagnostics, or user approval gates.
2. **Duplicate Viewport Image Pruning**:
   - Track exact SHA-256 hashes (or byte-identical payloads) of base64/data-URL viewport images across earlier turns.
   - Retain the most recent occurrence of each unique viewport image; replace older **exact duplicate** image payloads with a compact placeholder text marker referencing the image hash/turn so token bloat is avoided without losing history structure.

---

## 5. Endpoint, Network & Credential Security Invariants

1. **HTTPS Enforcement**: Remote endpoints MUST use `https://`. `http://` is allowed ONLY for loopback addresses (`localhost`, `127.0.0.1`, `::1`).
2. **Base URL Normalization**: Append `/v1` when only the root host/port is provided for OpenAI-compatible endpoints; preserve explicit custom path prefixes.
3. **HTTP Client Hardening**: Disable `AllowAutoRedirect` and disable ambient system proxies (`UseProxy = false`) by default on model API clients.
4. **Secret Isolation**:
   - Encrypt persisted API keys with OS-native user-scoped protection (`Windows DPAPI` on Windows via `ISecretStore`, never raw plaintext in `settings.json` by default).
   - Never inject API keys into WebView HTML/JS state or diagnostic dumps.
5. **Atomic Settings Persistence**: Write config changes to a temporary file in the same directory and atomically replace `settings.json`.
6. **Mid-Conversation Endpoint Switch**: If the user changes provider/endpoint mid-session and attempts to continue an existing conversation, require explicit user confirmation before transmitting existing conversation history to the new endpoint.
