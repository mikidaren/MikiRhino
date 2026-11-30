# Spec S1-02: Agent Session, ProjectWorkflow, Context Projection & Metering

**Status**: Ready after `S1-01` merges (Wave 2)  
**Dependencies**: `S1-01` (`MikiRhino.Core`, `MikiRhino.Providers`)  
**Target PR Scope**: `src/MikiRhino.Host.Abstractions` (agent-facing subset), `src/MikiRhino.Agent`, `tests/MikiRhino.Agent.Tests`, updated `MikiRhino.sln`.

---

## 1. Objective

Implement the deterministic agent orchestration core (`MikiRhino.Agent`) preserving every proven invariant in `docs/reference/legacy-invariants.md`, decoupled completely from RhinoCommon via `MikiRhino.Host.Abstractions`.

---

## 2. Out of Scope (Do NOT Implement Here)

- Do NOT reference `RhinoCommon`, `Eto`, or create `MikiRhino.Plugin` (covered in `S1-05`).
- Do NOT implement `MikiRhino.Skills` file parsing (covered in `S1-03`; accept `IReadOnlyList<ToolDefinition>` via abstractions).
- Do NOT edit `ui/`.

---

## 3. Exact File Layout

```text
src/
  MikiRhino.Host.Abstractions/
    MikiRhino.Host.Abstractions.csproj      # net8.0 -> references MikiRhino.Core (ZERO RhinoCommon)
    DocumentSnapshot.cs                     # DocumentSerial, DocumentName, Units, Tolerance, ActiveViewport, LayerCount, SelectionCount
    ToolExecutionContext.cs                 # DocumentSerial, CancellationToken
    ToolCallResult.cs                       # Success, ContentText, ViewportImageBase64?, CreatedIds, ModifiedIds, DeletedIds
    IToolRegistry.cs                        # ListTools(), InvokeAsync(name, args, ctx)
  MikiRhino.Agent/
    MikiRhino.Agent.csproj                  # net8.0 -> Core, Providers, Host.Abstractions
    Workflow/
      ModelingRunOptions.cs
      ReferenceInput.cs                     # InUnits(units) clears mismatched Width
      WorkflowStep.cs
      ProjectWorkflow.cs                    # Scale basis gate, readback tracking, failure resolution
    Context/
      ModelingContextProjection.cs          # 3-tier context summary + exact duplicate viewport image pruning
    Metering/
      ModelingRunMetrics.cs
      ModelingRunMeter.cs                   # counters & stopwatch timings only; never stores prompts/secrets
    Safety/
      ExecutionMode.cs                      # InteractiveApproval, YoloAutoApprove
      ApprovalRequest.cs                    # Kind: ToolWrite, DesignBasis, DestructiveChange, EndpointSwitch
      ISafetyGate.cs                        # Task<bool> RequestApprovalAsync(ApprovalRequest, ct)
      SafetyGate.cs                         # enforces non-bypassable gates even in YoloAutoApprove
    Session/
      ModelingSessionEvents.cs              # streaming callbacks (text, tool start/finish, metrics, status)
      ModelingSession.cs                    # multi-turn tool loop, architectural instructions, cancellation
tests/
  MikiRhino.Agent.Tests/
    MikiRhino.Agent.Tests.csproj            # xunit + Microsoft.NET.Test.Sdk
    ProjectWorkflowTests.cs
    ModelingContextProjectionTests.cs
    ModelingRunMeterTests.cs
    SafetyGateTests.cs
    ModelingSessionTests.cs
```

---

## 4. Behavioral Invariants (Must Match `docs/reference/legacy-invariants.md`)

1. **`ProjectWorkflow`**:
   - Tracks `Goal`, `Basis`, `BasisConfirmed`, `Steps`, `AwaitingReview`, `Accepted`, `HasUnresolvedFailures`.
   - `IsModifyingTool(name, readOnly)`: camera/read-only/export tools (`get_viewport_image`, `zoom_to_layer`, `zoom_to_object`, `set_camera`, `openbim_export_ifc`) do not count as geometry edits.
   - Any modifying tool sets `hasFreshReadback = false`; readback tools (`get_context`, `list_objects`, `inspect_geometry`, `openbim_inspect`) restore `hasFreshReadback = true` on success.
   - `BeginRun(units)`: if `BasisConfirmed` and `units` differs from `basisUnits`, invalidate `BasisConfirmed = false`, clear `approvedBasis`, reset steps to `pending`.
   - `ResolveFailure(failureId, correctiveOpId, readbackOpId, verification)`: strictly validates all three operation IDs exist in order and `verification` is non-empty.
2. **`SafetyGate`**:
   - When `ExecutionMode.YoloAutoApprove` is active, ordinary `ToolWrite` approvals succeed automatically.
   - `ApprovalKind.DesignBasis`, `ApprovalKind.DestructiveChange`, and `ApprovalKind.EndpointSwitch` MUST ALWAYS invoke the user approval handler and NEVER auto-approve under YOLO.
3. **`ModelingContextProjection`**:
   - Compact exact duplicate viewport images in history: retain latest occurrence of identical base64 image payloads, replace earlier exact duplicates with a compact text marker `[Previous identical viewport image omitted; hash=<short-sha256>]`.
   - Never drop tool call results, errors, or approval records.
4. **`ModelingRunMeter`**:
   - Tracks `ModelCalls`, `ModelResponses`, `CallsWithUsage`, `CallsWithoutUsage`, `CallsWithCacheUsage`, `InputTokens`, `OutputTokens`, `CachedInputTokens`, `MessageJsonBytes`, `ToolSchemaJsonBytes`, `WallTimeMs`, `ModelTimeMs`, `MeteringTimeMs`, `FirstTextMs`, `ToolDispatches`, `ToolErrors`, `UserQuestions`, `ApprovalChecks`, `DeclinedApprovals`, `Outcome`.
   - Unknown usage stays `null` (never fabricated as `0` when no calls reported usage).
5. **`ModelingSession`**:
   - Uses `IModelProvider` + `IToolRegistry` + `ISafetyGate` + `ModelingRunMeter`.
   - Enforces architectural system prompt defaults (exact NURBS/Extrusion/closed Brep, explicit `__rhino_doc__`, compare feature size vs tolerance, readback before claiming completion, English default responding in user language).
   - Handles cancellation cleanly and marks interrupted modifying runs as `ToolCompletionUnknown = true` so callers warn the user.

---

## 5. Required Automated Tests

1. `ProjectWorkflowTests`:
   - Basis approval gate & unit-change invalidation.
   - `ReferenceInput.InUnits` clears `Width` when units mismatch.
   - Readback invalidation after modifying tool, restoration after `inspect_geometry`/`list_objects`.
   - `ResolveFailure` rejects missing IDs, wrong ordering, or blank verification; accepts valid chain.
2. `SafetyGateTests`:
   - YOLO auto-approves `ToolWrite` but ALWAYS prompts for `DesignBasis`, `DestructiveChange`, and `EndpointSwitch`.
3. `ModelingContextProjectionTests`:
   - Duplicate viewport image payloads are pruned in older messages while preserving tool results and latest image.
   - Distinct viewport images are all preserved.
4. `ModelingRunMeterTests`:
   - Aggregates usage across multi-turn runs; keeps `CallsWithoutUsage` accurate when a provider returns `null` usage; validates overflow/null behavior.
5. `ModelingSessionTests`:
   - End-to-end mocked multi-turn session: text stream -> tool call -> safety approval -> tool execution -> readback -> final answer + populated `ModelingRunMetrics`.
   - Cancellation mid-tool sets `ToolCompletionUnknown = true`.

---

## 6. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
```
All builds and tests pass with zero warnings.
