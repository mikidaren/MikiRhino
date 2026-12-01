# Spec S3-02: Compliant On-Demand Optional IFC4 Export Runtime & Readback Verifier

**Status**: Ready after `S3-01` merges (Sprint 3 — Wave 2)  
**Dependencies**: `S3-01` (`MikiRhino.OpenBim`)  
**Target PR Scope**: `src/MikiRhino.Tools.Ifc` (pure `net8.0`), `src/MikiRhino.Plugin/Host/IfcToolsAdapter.cs`, `InProcessCadTools.cs` + `MikiRhino.Plugin.csproj` wiring, `scripts/check-ifc-runtime.ps1`, `tests/MikiRhino.Tools.Ifc.Tests`, `MikiRhino.sln`.

---

## 1. Objective

Deliver verified IFC4 export and semantic/geometry readback **without bundling GPL binaries into the MIT core `.yak` package**:
1. Core plugin remains lightweight and 100% MIT/permissive.
2. When an external, provenance-verified OCC-only (non-GPL) offline Python + IfcOpenShell runtime is installed at `%LOCALAPPDATA%\MikiRhino\runtimes\ifc\` (or explicit test/env override), `openbim_export_ifc` activates dynamically; when absent or invalid, the tool is cleanly omitted from the LLM tool catalog.

---

## 2. Out of Scope

- Do NOT bundle Python, IfcOpenShell, CGAL, or any GPL binaries inside this repository or `.yak` output.
- Do NOT overwrite existing `.ifc` files unless explicitly authorized.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Tools.Ifc/
    MikiRhino.Tools.Ifc.csproj              # net8.0 -> Core, Host.Abstractions, OpenBim (ZERO RhinoCommon)
    Models/
      IfcRuntimeManifest.cs                 # SchemaVersion, RuntimeVersion, LicenseProfile ("OCC-Only-Permissive-LGPL"), Files (RelativePath, Sha256, Bytes), ForbiddenModules ("cgal","manifold")
      IfcRuntimeStatus.cs                   # Available, Validated, DiagnosticKey, RuntimeRoot, PythonExePath
      IfcExportPlan.cs                      # OutputIfcPath, ProjectJsonPath, PythonArguments ("-I","-S","-B",...)
      IfcReadbackResult.cs                  # Success, EntityCounts, GeometryVerified, Errors
    Engines/
      IfcRuntimeLocator.cs                  # Resolves default %LOCALAPPDATA%\MikiRhino\runtimes\ifc or override path
      IfcProvenanceValidator.cs             # Verifies manifest schema, forbidden GPL module exclusion, and per-file SHA-256 digests
      IfcExportGuard.cs                     # Validates absolute .ifc path, non-overwrite check, builds isolated python -I -S -B process spec
      IfcReadbackParser.cs                  # Parses worker JSON output into IfcReadbackResult
    IfcToolDefinitions.cs                   # Tool descriptor for openbim_export_ifc
    Localization/
      IfcI18n.cs                            # en default + zh-CN
scripts/
  check-ifc-runtime.ps1                     # Validates an installed local optional IFC runtime directory against runtime-manifest.json
tests/
  MikiRhino.Tools.Ifc.Tests/
    MikiRhino.Tools.Ifc.Tests.csproj        # xunit
    IfcProvenanceValidatorTests.cs
    IfcExportGuardTests.cs
    IfcReadbackParserTests.cs
```

### RhinoCommon Adapter in `src/MikiRhino.Plugin/Host/IfcToolsAdapter.cs`
- At `InProcessCadTools` construction: check `IfcRuntimeLocator` + `IfcProvenanceValidator`.
  - **Only expose `openbim_export_ifc` in `ListTools()` when validated runtime is available**; otherwise omit it completely.
- When `openbim_export_ifc` is called:
  1. Verify synchronized `BuildingProject` exists in active `RhinoDoc` (refuse export if geometry drifted since last `openbim_apply`).
  2. Refuse export if Rhino currently has an open undo record (`doc.CurrentUndoRecordSerialNumber != 0`) or wait cleanly until recording ends.
  3. Enforce `IfcExportGuard` (absolute `.ifc` path, never overwrite existing file unless `overwrite: true` explicitly approved).
  4. Execute isolated Python worker (`-I -S -B`) with timeout & cancellation support, parse `IfcReadbackResult`, and return verified semantic + geometry counts.

---

## 4. Required Unit Tests (`tests/MikiRhino.Tools.Ifc.Tests`)

- `IfcProvenanceValidatorTests`: passes valid temp manifest with real computed SHA-256 hashes; rejects tampered file digest, path traversal in manifest entry, or forbidden `"cgal"` / GPL license profile.
- `IfcExportGuardTests`: rejects relative paths, non-`.ifc` paths, and existing target file when `overwrite = false`; verifies `-I -S -B` isolation flags.
- `IfcReadbackParserTests`: parses valid semantic/geometry readback JSON and surfaces worker error diagnostics cleanly without leaking sensitive host paths.

---

## 5. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new IFC tests passing.
