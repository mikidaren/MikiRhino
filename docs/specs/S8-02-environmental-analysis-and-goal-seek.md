# Spec S8-02: Pure-RhinoCommon Solar/View Analysis & Metric Goal-Seek Optimizer

**Status**: Ready to Execute (Sprint 8 — Wave 1, parallel with `S8-01` & `S8-03`)  
**Branch**: `feat/s8-02-environmental-analysis-and-goal-seek` (base: `main`)  
**Dependencies**: Merged Sprint 7 (`S7-01` + `S7-03`)  
**Target PR Scope**:
- `MikiRhino.sln` (register `src/MikiRhino.Tools.Analysis` & `tests/MikiRhino.Tools.Analysis.Tests`)
- `src/MikiRhino.Tools.Analysis/` (`MikiRhino.Tools.Analysis.csproj`, `Models/AnalysisModels.cs`, `Models/GoalSeekModels.cs`, `Engines/SolarPositionCalculator.cs`, `Engines/SolarAnalysisEngine.cs`, `Engines/ViewQualityEngine.cs`, `Engines/GoalSeekOptimizer.cs`, `AnalysisToolDefinitions.cs`, `Localization/AnalysisI18n.cs`)
- `src/MikiRhino.Plugin/` (`MikiRhino.Plugin.csproj`, `Host/AnalysisToolsAdapter.cs`, additive registration in `Host/InProcessCadTools.cs`)
- `skills/builtin/analyze/SKILL.md`
- `tests/MikiRhino.Tools.Analysis.Tests/` (`SolarPositionCalculatorTests.cs`, `SolarAnalysisEngineTests.cs`, `ViewQualityEngineTests.cs`, `GoalSeekOptimizerTests.cs`, `AnalysisToolsProtocolTests.cs`)

---

## 1. Objective

Empower architects with **zero-external-plugin physical environmental intelligence and goal-driven parametric form optimization**:
1. **Pure-RhinoCommon Solar Hours Analysis (`analysis_solar_hours`)**: deterministic NOAA sun vectors + native ray occlusion checks over target facades/courtyards/plazas, rendering vertex-color heatmaps via `DisplayConduit` and 3D HUD extreme callouts (`S6-01`) with zero external plugins (no Ladybug/Radiance required).
2. **View Quality & Sky View Factor (`analysis_view_quality`)**: deterministic hemispherical/horizontal ray-fan sampling computing Sky View Factor (SVF), horizontal openness, and optional landmark visibility.
3. **Constrained Metric Goal-Seek Optimizer (`parametric_goal_seek`)**: searches parametric slider domains against architectural targets & constraints (e.g., `GFA in [38000, 40000] m²`, `Height <= 120 m`, `WWR <= 45%`, `SolarCompliance >= 75%`), automatically selecting 2–4 distinct compliant candidates and pushing them straight into `DesignOptionStore` (`S7-03` A/B/C Option Explorer)!

---

## 2. Out of Scope & Architectural Redlines

- **Zero `RhinoCommon` / `Grasshopper` references** inside `MikiRhino.Tools.Analysis`! Keep all solar math, analysis sampling, color ramps, and Goal-Seek optimization pure `net8.0` against an `IRayOccludeQuery` / `IGoalSeekEvaluator` abstraction tested on Ubuntu + Windows CI.
- **Keep UI changes minimal/zero** to avoid merge conflicts with `S8-01` and `S8-03`: reuse existing `IPreviewConduit` (`DisplayConduit` preview + HUD callouts) and `DesignOptionStore` (`options_present`) from `S7-03`!
- **Zero GPL/AGPL dependencies**.
- **Bounded Execution Caps**: cap analysis sample points (`<= 2500`), sun/sky rays (`<= 24` sun hours or `<= 64` sky directions per point), and Goal-Seek evaluations (`<= 64` total evaluations) so runs stay responsive inside Rhino.
- **Non-Destructive Default**: analysis heatmaps and Goal-Seek candidates MUST only alter previews (`DisplayConduit` / Option Explorer) until explicitly committed via `options_commit` behind `SafetyGate`.

---

## 3. Exact Contracts & Specifications

### 3.1 Solar Vector & Direct Sun-Hours Engine (`SolarPositionCalculator.cs` & `SolarAnalysisEngine.cs`)
- **`SolarPositionCalculator.ComputeSunPosition(double latitudeDeg, double longitudeDeg, DateTime utcTime)`** -> `SolarPosition(double AltitudeDeg, double AzimuthDeg, Vector3D DirectionEastNorthUp, bool IsAboveHorizon)`:
  - Standard NOAA solar declination + equation of time formulas; returns unit vector in `(X=East, Y=North, Z=Up)` coordinates.
  - Verified against known astronomical benchmarks (Beijing `39.904°N`, London `51.507°N`, Equator `0°` on Summer Solstice June 21, Winter Solstice Dec 21, Vernal Equinox Mar 20 within `<= 1.5°` altitude/azimuth tolerance).
- **`SolarAnalysisEngine.AnalyzeAsync(SolarAnalysisRequest request, IRayOccludeQuery occluder, CancellationToken ct)`**:
  - Inputs: `LatitudeDeg` (`[-85, 85]`), `LongitudeDeg` (`[-180, 180]`), `UtcOffsetHours`, `Month` (`1..12`), `Day` (`1..31`), `StartHour` (`0..23`), `EndHour` (`StartHour..24`), `StepMinutes` (`15 | 30 | 60`), `RequiredHours` (e.g., `2.0`), `SamplePoints` (`AnalysisSamplePoint[]`: `Id`, `Point3D Position`, `Vector3D Normal`, capped `1..2500`).
  - Back-face culling: if `Dot(point.Normal, sunDir) <= 0` or `!sunPos.IsAboveHorizon`, skip ray test immediately (zero wasted ray casts).
  - Returns `SolarAnalysisReport`: `MinHours`, `MeanHours`, `MaxHours`, `ComplianceRatePct`, `PointResults` (including normalized thermal/Viridis `(R, G, B)` byte tuple), and `HudSuggestions` (worst deficit + best hotspot callout labels).

### 3.2 View Quality & Sky View Factor Engine (`ViewQualityEngine.cs`)
- Evaluates `ViewQualityRequest` (`SamplePoints`, `RayCount` `16..64`, optional `TargetLandmarks[]` `Point3D`) using deterministic Fibonacci hemisphere + horizontal ring ray directions via `IRayOccludeQuery`:
  - Computes per-point `SkyViewFactor` (`0..1`), `HorizontalOpennessPct` (`0..100`), optional `LandmarkVisibilityPct`, normalized RGB ramp, and summary statistics (`MeanSkyViewFactor`, `MeanOpennessPct`, `MeanLandmarkPct`).

### 3.3 Constrained Metric Goal-Seek Optimizer (`GoalSeekOptimizer.cs`)
- Inputs (`GoalSeekRequest`):
  - `string TargetId` (Grasshopper document ID or parametric skill slug),
  - `IReadOnlyList<GoalSeekParameterDomain> Parameters` (`Name`, `Min`, `Max`, `Step`, `1..12` parameters),
  - `IReadOnlyList<GoalSeekConstraint> Constraints` (`MetricName`, `MinValue?`, `MaxValue?`, `TargetValue?`, `Weight`),
  - `int OptionCount` (`2..4`, default `3`),
  - `int MaxEvaluations` (`4..64`, default `32`),
  - `int Seed = 42` (deterministic!).
- Algorithm:
  1. Phase 1 (~70% budget): deterministic seeded **Latin Hypercube Sampling** quantized to each parameter's valid `Step` within `[Min, Max]`.
  2. Phase 2 (~30% budget): coordinate-step local refinement around the top-scoring feasible/least-penalty seeds.
  3. Scoring: strictly penalizes hard constraint violations proportionally before ranking by closeness to `TargetValue` (soft preference).
  4. **Diversity Selection**: greedily picks `OptionCount` (`2..4`) top candidates enforcing minimum normalized parameter-space Euclidean distance (`>= 0.15`) when available, labeling them codes `"A"`, `"B"`, `"C"`, (`"D"`).
- Output (`GoalSeekResult`): `TotalEvaluations`, `FeasibleCount`, `Candidates` (`OptionCode`, `ParameterValues`, `Metrics`, `IsCompliant`, `PenaltyScore`).

### 3.4 Host Adapter & Tools (`AnalysisToolsAdapter.cs` & `AnalysisToolDefinitions.cs`)
- `AnalysisToolsAdapter.cs` implements `IRayOccludeQuery` using `Rhino.Geometry.Intersect.Intersection.MeshRay` against active scene Brep/Extrusion/Mesh render meshes (plus `Site::Buildings` obstacles when present) and wires `GoalSeekOptimizer` to either GH preview evaluations (via `GrasshopperToolsAdapter` / `DesignOptionStore`) or analytical surrogate callbacks + emits `DesignOptionSet` directly (`options_present`) when `presentOptions: true`!
- Tools:
  - `analysis_solar_hours` (`ReadOnly: true`)
  - `analysis_view_quality` (`ReadOnly: true`)
  - `parametric_goal_seek` (`ReadOnly: false`, non-destructive preview + Option Explorer registration)
- Add bilingual `/analyze` built-in skill at `skills/builtin/analyze/SKILL.md` (verify `SkillLoaderTests` & `test-packaging.ps1` stay green!).

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Tools.Analysis.Tests/SolarPositionCalculatorTests.cs`: checks NOAA sun vectors across Beijing/London/Equator solstices & equinoxes (midnight sun/night edge cases + day/hour invariants).
2. `tests/MikiRhino.Tools.Analysis.Tests/SolarAnalysisEngineTests.cs`: deterministic ray-box occlusion mock verifies open courtyard vs. tall south tower shadow casting lowers `MeanHours` and `ComplianceRatePct` accurately and caps point counts cleanly.
3. `tests/MikiRhino.Tools.Analysis.Tests/ViewQualityEngineTests.cs`: unobstructed sky gives SVF `~1.0`; surrounded courtyard box drops SVF proportionally; landmark visibility ray occlusion matches expectation.
4. `tests/MikiRhino.Tools.Analysis.Tests/GoalSeekOptimizerTests.cs`: finds compliant candidates matching `GfaM2 in [38000, 40000]` & `HeightM <= 120` within `<= 64` evaluations, enforces step snapping, returns 2–4 distinct diverse options, and cleanly ranks least-penalty options when constraints are infeasible.
5. `tests/MikiRhino.Tools.Analysis.Tests/AnalysisToolsProtocolTests.cs`: schema validation, bilingual `AnalysisI18n` parity, and `/analyze` `SKILL.md` parsing.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh8 --no-restore
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9 --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-packaging.ps1
```
Zero compile warnings, zero errors on both `rh8` and `rh9`, Ubuntu + Windows CI green, packaging checks green.
