# Spec S2-02: `/sync` CAD Audit, Layer/Block Governance & GFA/WWR Metrics Pack

**Status**: Ready after `S2-01` merges (Sprint 2 — Wave 2)  
**Dependencies**: `S2-01`  
**Target PR Scope**: `src/MikiRhino.Tools.Sync` (pure `net8.0`), `tests/MikiRhino.Tools.Sync.Tests`, `MikiRhino.Plugin` tool adapter wiring, `skills/builtin/sync/SKILL.md` & `skills/builtin/audit/SKILL.md`, `MikiRhino.sln`.

---

## 1. Objective

Deliver deterministic, commercial-grade parity with Reer AI's `/sync` and scene-auditing capabilities — backed by a pure `net8.0` calculation/planning engine (`MikiRhino.Tools.Sync`) so all math, naming rules, and WWR/GFA diagnostics are 100% unit-tested in CI.

---

## 2. Out of Scope

- Do NOT modify `MikiRhino.Providers`, `MikiRhino.Agent`, or `ui/` (use existing tool call & `DiffUpdated` / `PreviewConduit` contracts).
- Do NOT put `RhinoCommon` references inside `src/MikiRhino.Tools.Sync`.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Tools.Sync/
    MikiRhino.Tools.Sync.csproj             # net8.0 -> Core, Host.Abstractions (ZERO RhinoCommon)
    Models/
      SceneAuditInput.cs                    # Layers, Objects (Id, Name, LayerPath, ObjectType, BlockId?, IsValid, NakedEdgeCount, BoundingBoxVolume, AreaM2?, Normal?, RoleTag?)
      SceneAuditReport.cs                   # EmptyLayers, InvalidObjects, UnnamedObjects, MicroObjects, DuplicateBlockGroups, NamingViolations
      CleanupPlan.cs                        # Deterministic LayerRenames, LayerDeletes, ObjectRenames, BlockConsolidations
      GfaRequest.cs & GfaReport.cs          # LevelBandHeightM, PerLevelAreas, TotalGfaM2, Warnings
      WwrRequest.cs & WwrReport.cs          # MaxWwrThreshold, OrientationBreakdown (N/S/E/W/Roof), OverallWwr, ViolatingObjectIds
    Engines/
      SceneAuditEngine.cs                   # Pure deterministic scene diagnostics
      CleanupPlanner.cs                     # Builds deterministic CleanupPlan (AIA/ISO-13567/Normalized rules)
      ArchitecturalMetricsEngine.cs         # Exact GFA (unit-normalized to m^2) & orientation-binned WWR + violation IDs
tests/
  MikiRhino.Tools.Sync.Tests/
    SceneAuditEngineTests.cs
    CleanupPlannerTests.cs
    ArchitecturalMetricsEngineTests.cs
```

### RhinoCommon Tool Bindings in `src/MikiRhino.Plugin/Host/SyncToolsAdapter.cs`
Register 5 deterministic tools in `InProcessCadTools` (with `Host.Abstractions` definitions & schemas):
1. `sync_audit_scene` (`readOnly: true`): snapshots active RhinoDoc layers/objects/blocks -> runs `SceneAuditEngine` -> returns structured JSON report.
2. `sync_plan_cleanup` (`readOnly: true`): runs `CleanupPlanner` with requested rule preset (`aia`, `iso13567`, `clean`) -> returns dry-run `CleanupPlan` + populates `IPreviewConduit` highlights for affected objects.
3. `sync_apply_cleanup` (`readOnly: false`, requires plan hash match + atomic `RhinoTransactionScope`): executes planned layer renames/purges, object naming, and duplicate block definition replacement in RhinoDoc.
4. `sync_compute_gfa` (`readOnly: true`): extracts planar floor surfaces/extrusions matching layer/filter -> converts document units accurately to square metres -> returns `GfaReport`.
5. `sync_compute_wwr` (`readOnly: true`): classifies wall vs glazing surfaces by layer/user-text/material hint, bins facade normals (`N/E/S/W`), computes per-orientation WWR, highlights violating glazing/wall IDs in red via `IPreviewConduit` when `highlightViolations = true`, and returns `WwrReport`.

Update `skills/builtin/sync/SKILL.md` and `skills/builtin/audit/SKILL.md` to reference these exact tool names and readback rules.

---

## 4. Required Unit Tests (`tests/MikiRhino.Tools.Sync.Tests`)

- `SceneAuditEngineTests`: empty layers, invalid Brep / naked edge detection, micro-geometry below `tolerance`, duplicate block signature grouping.
- `CleanupPlannerTests`: deterministic rename ordering, protected layer preservation (`Default`), zero self-referencing rename cycles.
- `ArchitecturalMetricsEngineTests`:
  - Unit conversion tests (mm, cm, m, ft -> m^2) ensuring zero metre/millimetre confusion.
  - Multi-level GFA grouping accuracy.
  - Orientation binning (`N`, `E`, `S`, `W`) and exact `ViolatingObjectIds` when WWR exceeds threshold (e.g., `0.62 > 0.45`).

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new Sync tests passing.
