# Spec S4-04: Built-in `MikiRhinoSelfTest` In-Rhino 8 & 9 Automated Hardware UAT Command

**Status**: Ready for ChatGPT Cloud (Sprint 4 — Wave 1, parallel with `S4-01`, `S4-02`, `S4-03`)  
**Dependencies**: Milestone 3 merged on `main`  
**Target PR Scope**: `src/MikiRhino.Host.Abstractions/Diagnostics/SelfTestReport.cs`, `src/MikiRhino.Plugin/Commands/MikiRhinoSelfTestCommand.cs`, `tests/MikiRhino.Host.Tests/SelfTestReportTests.cs`.

---

## 1. Objective

Provide a one-command, non-destructive, repeatable hardware verification suite inside real Rhino 8.20+ and Rhino 9 (`MikiRhinoSelfTest`) so the user/architect can verify every native RhinoCommon integration in under 5 seconds:
1. Refuses to run on a modified/unsaved user document (`doc.Modified == true` or non-empty document unless explicit `--allow-nonempty` or clean scratch doc check) so user models are never accidentally touched.
2. Executes 7 live checks and rolls back every created test object cleanly via `RhinoTransactionScope` + `RhinoDoc.Undo()`, verifying final object count == initial object count:
   - Step 1: Rhino host & SDK probe (Rhino version, `.NET` runtime, `RhinoTarget`, unit system, tolerance)
   - Step 2: `RhinoTransactionScope` + exact Brep creation + `inspect_geometry` volume/validity check
   - Step 3: `RhinoPreviewConduit` attach/highlight/clear cycle
   - Step 4: Atomic rollback check (0 stray test objects remaining)
   - Step 5: `RhinoPythonRunner` explicit `__rhino_doc__` execution check
   - Step 6: `OpenBimToolsAdapter` + `SyncToolsAdapter` + `DrawingToolsAdapter` schema/dry-run probe
   - Step 7: `MikiRhinoPanel` embedded HTML resource & CSP policy check
3. Prints a crisp summary to Rhino's command line and optionally writes JSON/Markdown report to a non-overwriting path.

---

## 2. Out of Scope

- Do NOT modify any user document without safety guard confirmation.
- Do NOT require live LLM API keys or network access to run `MikiRhinoSelfTest`.

---

## 3. Exact File Layout & Contracts

```text
src/
  MikiRhino.Host.Abstractions/
    Diagnostics/
      SelfTestReport.cs                     # SelfTestStepResult, SelfTestSuiteReport, SelfTestGuard (dirty/non-empty doc rule), ToMarkdown(), ToJson()
src/
  MikiRhino.Plugin/
    Commands/
      MikiRhinoSelfTestCommand.cs           # Rhino Command "MikiRhinoSelfTest" running all 7 checks safely
tests/
  MikiRhino.Host.Tests/
    SelfTestReportTests.cs                  # Tests SelfTestGuard (blocks dirty/non-empty unless allowed), JSON/Markdown formatting, pass/fail rollup
```

---

## 4. Definition of Done

```bash
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all existing + new SelfTest unit tests passing.
