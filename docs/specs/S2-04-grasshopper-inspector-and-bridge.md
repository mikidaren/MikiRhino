# Spec S2-04: `/grasshopper` Graph Inspector, Safe Parameter Controller & GH-as-Skill Bridge

**Status**: Ready after `S2-01` merges (Sprint 2 — Wave 2, parallel with `S2-02` & `S2-03`)  
**Dependencies**: `S2-01`  
**Target PR Scope**: `src/MikiRhino.Tools.Grasshopper` (pure `net8.0`), `tests/MikiRhino.Tools.Grasshopper.Tests`, `MikiRhino.Plugin` optional late-bound GH adapter, `skills/builtin/grasshopper/SKILL.md`, remove hardcoded fallback in `MikiRhinoPanel.cs`, `MikiRhino.sln`.

---

## 1. Objective

Deliver commercial parity with Reer AI's `/grasshopper` workflow AND connect `SkillExecutionMode.Grasshopper` from our open **Miki Skills** engine:
1. Parse `.ghx` XML definitions and live Grasshopper document graphs into clean, token-efficient snapshots (components, wires, warnings/errors, sliders, panels, toggles).
2. Validate parameter edits safely (clamping/rejecting out-of-range slider values) before applying.
3. Keep `MikiRhino.Plugin` cleanly loadable even if Grasshopper is not currently open or loaded (late-bound / reflection-guarded Grasshopper integration, zero hard assembly load crash).

---

## 2. Out of Scope

- Do NOT require `Grasshopper.dll` NuGet packages in `MikiRhino.Tools.Grasshopper` (keep it pure `net8.0`, 100% testable in Linux CI).
- Do NOT auto-execute unapproved script patches in Grasshopper components.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Tools.Grasshopper/
    MikiRhino.Tools.Grasshopper.csproj      # net8.0 -> Core, Host.Abstractions, Skills (ZERO RhinoCommon/Grasshopper)
    Models/
      GhGraphSnapshot.cs                    # DocumentName, Components, Wires, Parameters (Sliders, Panels, Toggles), Diagnostics (Warnings, Errors)
      GhParameterControl.cs                 # InstanceGuid, NickName, Kind (Slider|Panel|BooleanToggle), Min?, Max?, Decimals?, CurrentValue
      GhParameterPatch.cs                   # Target (Guid or NickName), RequestedValue, ClampedOrValid, Reason
    Engines/
      GhxGraphParser.cs                     # Deterministic .ghx XML archive parser (System.Xml.Linq)
      GhParameterPatchPlanner.cs            # Validates bounds, decimal precision, boolean/panel types; flags ambiguous nicknames
      GhSkillParameterBinder.cs             # Maps SkillDefinition (executionMode: grasshopper) arguments -> validated GhParameterPatch list
skills/
  builtin/
    grasshopper/SKILL.md                    # Real /grasshopper skill (replaces hardcoded fallback in MikiRhinoPanel.cs)
tests/
  MikiRhino.Tools.Grasshopper.Tests/
    Fixtures/sample-pavilion.ghx            # Minimal realistic .ghx fixture with sliders, panel, component & wire
    GhxGraphParserTests.cs
    GhParameterPatchPlannerTests.cs
    GhSkillParameterBinderTests.cs
```

### Optional Late-Bound Grasshopper Adapter in `src/MikiRhino.Plugin/Host/GrasshopperToolsAdapter.cs`
Register 3 tools in `InProcessCadTools`:
1. `gh_inspect_graph` (`readOnly: true`): if `ghxPath` is supplied, parses `.ghx` via `GhxGraphParser`; otherwise inspects the active Grasshopper document via safe late-bound `Grasshopper.Instances.ActiveCanvas?.Document` (returns a clear localized diagnostic message if Grasshopper is not loaded/open).
2. `gh_set_parameters` (`readOnly: false`, safety-gate approval): validates requested parameter patches via `GhParameterPatchPlanner`, applies slider/panel/toggle updates inside Grasshopper undo recording, triggers `NewSolution(false)`, and reports any runtime component errors/warnings.
3. `gh_patch_script_component` (`readOnly: false`, safety-gate approval): reads or updates a named GH Python/C# script component's code property with Grasshopper undo support and re-runs `NewSolution(false)`.

Remove the hardcoded `"grasshopper-guidance"` fallback in `MikiRhinoPanel.cs` so `/grasshopper` loads directly from `skills/builtin/grasshopper/SKILL.md` (and update `BuiltinSkillsValidationTests` if needed so all 4 built-in skills validate cleanly!).

---

## 4. Required Unit Tests (`tests/MikiRhino.Tools.Grasshopper.Tests`)

- `GhxGraphParserTests`: parses `sample-pavilion.ghx` extracting components, wires, slider bounds/current value, panel text, and simulated error/warning messages; rejects malformed XML safely.
- `GhParameterPatchPlannerTests`: enforces slider `[min, max]` validation, rejects out-of-range or NaN inputs, resolves by GUID or unique NickName, flags ambiguous NickNames.
- `GhSkillParameterBinderTests`: binds a `SkillExecutionMode.Grasshopper` `SkillDefinition` + JSON args into validated `GhParameterPatch` list.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new Grasshopper tests passing.
