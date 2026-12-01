# Spec S3-01: Generalized Multi-Storey OpenBIM & Spatial Circulation Reviewer (`/openbim`)

**Status**: Ready for ChatGPT Cloud (Sprint 3 — Wave 1)  
**Dependencies**: Sprint 2 merged on `main`  
**Target PR Scope**: `src/MikiRhino.OpenBim` (pure `net8.0`), `tests/MikiRhino.OpenBim.Tests`, `src/MikiRhino.Plugin/Host/OpenBimToolsAdapter.cs`, `InProcessCadTools.cs` + `MikiRhino.Plugin.csproj` wiring, `skills/builtin/openbim/SKILL.md`, `tests/MikiRhino.Skills.Tests/BuiltinSkillsValidationTests.cs`, `MikiRhino.sln`.

---

## 1. Objective

Deliver MikiRhino's #1 differentiator over closed SaaS CAD copilots (e.g., Reer AI): a generalized, MIT-licensed, multi-storey **Lightweight OpenBIM & Deterministic Spatial Reviewer** that:
1. Models arbitrary multi-storey architectural programs (orthogonal or polygonal spaces, walls with through-openings, slabs, shared reusable component types, stairs/vertical circulation links) with exact NURBS/Extrusion/closed Brep Rhino geometry and shared Blocks.
2. Enforces optimistic `Revision` concurrency control and localized incremental updates (floor edits affect dependent elements only; shared type edits propagate to matching instances).
3. Performs deterministic geometric & topological self-checks (`SpatialReviewEngine`) on actual current geometry—checking area programs, envelope containment, room overlaps, wall clashes, conceptual opening passability, and multi-floor circulation reachability.

---

## 2. Out of Scope

- Do NOT bundle Python/IfcOpenShell or implement IFC4 file export here (covered in `S3-02`, which builds on `MikiRhino.OpenBim`).
- Do NOT put `RhinoCommon` references inside `src/MikiRhino.OpenBim`.
- Conceptual spatial checks MUST explicitly state they are engineering/design sanity checks, NOT statutory building-code, fire-egress, or structural certification.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.OpenBim/
    MikiRhino.OpenBim.csproj                # net8.0 -> Core, Host.Abstractions (ZERO RhinoCommon)
    Models/
      BuildingProject.cs                    # ProjectId, Name, Revision, Levels, Grids, ComponentTypes, Spaces, Walls, Slabs, Openings, Stairs
      SpacePolygon.cs                       # Id, LevelId, Name, Vertices (2D points in metres), TargetAreaM2 (Min, Target, Max), IsEntry
      BuildingElements.cs                   # WallSegment (Start, End, ThicknessM, HeightM), Opening (HostWallId, Kind, OffsetM, ClearWidthM, ClearHeightM, SillHeightM), SlabElement, StairLink (FromLevelId, ToLevelId, LandingSpaceIds, WidthM), ComponentType
      ProjectPatch.cs                       # ExpectedRevision, upsert/remove deltas for levels, types, spaces, walls, openings, slabs, stairs
      SpatialReviewReport.cs                # Passed, Fingerprint, AreaFindings, OverlapFindings, OpeningFindings, CirculationFindings, FailingElementIds, Disclaimer
    Engines/
      PolygonGeometry2D.cs                  # Exact shoelace area, point-in-polygon, segment intersection, polygon-polygon overlap, min-distance
      ProjectEngine.cs                      # Parse, Validate, ApplyPatch (expectedRevision guard), ComputeCanonicalFingerprint
      SpatialReviewEngine.cs                # Area program, envelope containment, space overlap, wall clash, door/opening passability (>=0.60m x >=1.80m), BFS multi-floor reachability from entry spaces
    OpenBimToolDefinitions.cs               # Tool descriptors for openbim_catalog, openbim_apply, openbim_inspect, openbim_review_spatial
    Localization/
      OpenBimI18n.cs                        # en default + zh-CN messages
skills/
  builtin/
    openbim/SKILL.md                        # /openbim skill guidance
tests/
  MikiRhino.OpenBim.Tests/
    MikiRhino.OpenBim.Tests.csproj          # xunit
    PolygonGeometry2DTests.cs
    ProjectEngineTests.cs
    SpatialReviewEngineTests.cs
```

### RhinoCommon Adapter in `src/MikiRhino.Plugin/Host/OpenBimToolsAdapter.cs`
Register 4 deterministic tools in `InProcessCadTools`:
1. `openbim_catalog` (`readOnly: true`): returns schema/topics (`tools`, `project`, `levels`, `grids`, `spaces`, `walls`, `slabs`, `openings`, `stairs`, `types`) from the synchronized project stored in `RhinoDoc` document user text.
2. `openbim_apply` (`readOnly: false`, safety-gate approval + atomic `RhinoTransactionScope`): parses full `project` or incremental `patch` (with `expectedRevision`), validates via `ProjectEngine`, builds/updates exact native Rhino `Extrusion`/`Brep` geometry + `InstanceDefinition`/`InstanceObject` shared Blocks, and persists synchronized project JSON + fingerprint in document user text.
3. `openbim_inspect` (`readOnly: true`): reads back actual Rhino objects by tracked IDs, verifies Brep validity, solid volumes, and through-openings, and detects if manual edits drifted from stored project fingerprint (invalidating any stale review status).
4. `openbim_review_spatial` (`readOnly: true`): runs `SpatialReviewEngine` against synchronized geometry/model state, optionally highlights `FailingElementIds` in red via `IPreviewConduit`, and returns bounded ID-tagged diagnostics + disclaimer.

Update `tests/MikiRhino.Skills.Tests/BuiltinSkillsValidationTests.cs` so the 5 built-in skills (`sync`, `drawing`, `audit`, `grasshopper`, `openbim`) all validate cleanly.

---

## 4. Required Unit Tests (`tests/MikiRhino.OpenBim.Tests`)

- `PolygonGeometry2DTests`: convex & L-shaped non-convex polygon area, point-in-polygon, overlapping rooms, edge tolerances.
- `ProjectEngineTests`: 3-storey polygonal project validation, optimistic `expectedRevision` rejection, localized patch updating one level without regenerating unrelated levels, canonical fingerprint stability.
- `SpatialReviewEngineTests`:
  - Area min/max violation detection.
  - Overlapping spaces & space-outside-envelope detection.
  - Narrow/low door detection (`clearWidth < 0.60m` or `clearHeight < 1.80m`).
  - Multi-floor circulation reachability: passes when entry -> stair -> upper rooms are connected via passable doors; fails with exact unreachable `SpaceId`s when a door is blocked or stair link is missing.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new OpenBIM tests passing.
