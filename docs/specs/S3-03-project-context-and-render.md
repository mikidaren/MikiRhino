# Spec S3-03: Cross-File Project Context (`File3dm`) & `/render` Viewport Styling Pack

**Status**: Ready for ChatGPT Cloud (Sprint 3 — Wave 1, parallel with `S3-01`)  
**Dependencies**: Sprint 2 merged on `main`  
**Target PR Scope**: `src/MikiRhino.Tools.Project` (pure `net8.0`), `tests/MikiRhino.Tools.Project.Tests`, `src/MikiRhino.Plugin/Host/ProjectAndRenderToolsAdapter.cs`, `InProcessCadTools.cs` + `MikiRhino.Plugin.csproj` wiring, `skills/builtin/render/SKILL.md`, `tests/MikiRhino.Skills.Tests/BuiltinSkillsValidationTests.cs`, `MikiRhino.sln`.

---

## 1. Objective

Deliver commercial parity with **Reer Projects** (cross-file local context without uploading heavy CAD files to external servers) and Reer's **`/render`** (viewport presentation styles + batch angle captures):
1. Manage local `.miki-rhino/project.json` manifests linking sibling `.3dm` models and reference images securely on disk.
2. Read linked `.3dm` files silently via `Rhino.FileIO.File3dm` to summarize layers, object counts, units, and bounding extents within strict token budgets.
3. Apply deterministic architectural viewport display presets and batch-capture named/preset camera angles to `.png` files with non-overwrite protection.

---

## 2. Out of Scope

- Do NOT upload linked `.3dm` or image files to any remote cloud server.
- Do NOT put `RhinoCommon` references inside `src/MikiRhino.Tools.Project`.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Tools.Project/
    MikiRhino.Tools.Project.csproj          # net8.0 -> Core, Host.Abstractions (ZERO RhinoCommon)
    Models/
      ProjectManifest.cs                    # ProjectName, Links (LinkedFileEntry: Id, RelativePath, Kind [Model3dm|ReferenceImage], RoleNote, AddedUtc), Notes
      LinkedModelSummary.cs                 # RelativePath, Units, LayerCount, ObjectCountsByType, BoundingBoxMinMax?, Truncated
      RenderPreset.cs                       # Id (clay|arctic|diagram-pen|shaded|rendered), CameraPreset (iso-ne|iso-sw|eye-level|top-plan|elevation-n|elevation-s|elevation-e|elevation-w)
      RenderCapturePlan.cs                  # OutputDirectory, FilePrefix, Width, Height (<=4096), Overwrite, Views
    Engines/
      ProjectManifestStore.cs               # Atomic JSON load/save + strict relative path traversal rejection
      LinkedContextBudgeter.cs              # Summarizes linked files within configurable byte/entry token budget
      RenderPresetCatalog.cs                # Built-in presets + resolution bounds + non-overwrite .png output path guard
    ProjectAndRenderToolDefinitions.cs      # Tool descriptors for project_link_files, project_query_linked_files, render_apply_viewport_style, render_capture_views
    Localization/
      ProjectRenderI18n.cs                  # en default + zh-CN
skills/
  builtin/
    render/SKILL.md                         # /render skill guidance
tests/
  MikiRhino.Tools.Project.Tests/
    MikiRhino.Tools.Project.Tests.csproj    # xunit
    ProjectManifestStoreTests.cs
    LinkedContextBudgeterTests.cs
    RenderPresetCatalogTests.cs
```

### RhinoCommon Adapter in `src/MikiRhino.Plugin/Host/ProjectAndRenderToolsAdapter.cs`
Register 4 deterministic tools in `InProcessCadTools`:
1. `project_link_files` (`readOnly: false`, approval-gated): adds/removes local sibling `.3dm` or reference image entries in `<docDir>/.miki-rhino/project.json` (validating relative path safety inside project root).
2. `project_query_linked_files` (`readOnly: true`): reads linked `.3dm` files via `Rhino.FileIO.File3dm.Read(...)` (without opening UI tabs) and returns `LinkedContextBudgeter` compact metadata summaries.
3. `render_apply_viewport_style` (`readOnly: false`, reversible): switches active viewport display mode (`Shaded`, `Rendered`, `Arctic`, `Pen`, etc.) and/or camera preset (`iso-ne`, `top-plan`, etc.) cleanly.
4. `render_capture_views` (`readOnly: false`, non-overwrite guard): captures active/preset views via `ViewCapture` at bounded resolution (`<= 4096x4096`), refuses overwriting existing `.png` files unless `overwrite: true`, and verifies non-empty files on disk.

Update `tests/MikiRhino.Skills.Tests/BuiltinSkillsValidationTests.cs` to cover `render` cleanly (note: coordinate cleanly if `S3-01` also adds `openbim` — e.g., test all discovered skills in `skills/builtin/` or verify expected minimum set!).

---

## 4. Required Unit Tests (`tests/MikiRhino.Tools.Project.Tests`)

- `ProjectManifestStoreTests`: atomic round-trip persistence; rejects `../escape.3dm`, rooted paths, and duplicate IDs.
- `LinkedContextBudgeterTests`: enforces entry/byte caps deterministically and marks `Truncated = true` cleanly when exceeded.
- `RenderPresetCatalogTests`: validates all built-in display & camera presets, rejects resolution `< 64` or `> 4096`, and blocks overwriting existing `.png` files unless approved.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new Project/Render tests passing.
