# Spec S1-05: `ICadHost` Contracts, In-Process Rhino 8 & 9 Tool Host & Preview Conduit

**Status**: Ready after `S1-01`, `S1-02`, `S1-03`, `S1-04` merge (Wave 3)  
**Dependencies**: `S1-01`, `S1-02`, `S1-03`, `S1-04`  
**Target PR Scope**: Expanded `src/MikiRhino.Host.Abstractions`, new `src/MikiRhino.Plugin`, `rhino-package/manifest.yml`, `tests/MikiRhino.Host.Tests`, updated `MikiRhino.sln`.

---

## 1. Objective

Deliver the Milestone 0 **Rhino 8 & Rhino 9** dual-target Windows plugin shell (`MikiRhino.Plugin`) powered by **in-process `RhinoCommon`** instead of fragile `RhinoAIHost` reflection or `_MCPStart`, featuring atomic single-turn `UndoRecord` transactions, a `DisplayConduit` geometry preview/highlight controller, and the Eto Dockable Panel hosting the embedded `ui/dist/index.html` bundle.

---

## 2. Out of Scope (Do NOT Implement Here)

- Do NOT call `Rhino.AI.RhinoAIHost` via reflection or invoke `_MCPStart`.
- Do NOT bundle Python/IfcOpenShell binaries yet (handled cleanly in Milestone 3).
- Do NOT implement full `/drawing` PDF export or `/grasshopper` graph editing yet (Milestone 2).

---

## 3. Exact File Layout

```text
rhino-package/
  manifest.yml                              # Yak package metadata: miki-rhino, version 0.2.0, Rhino 8 & 9 Win
src/
  MikiRhino.Host.Abstractions/              # expanded (still ZERO RhinoCommon dependency)
    ITransactionScope.cs                    # Begin(description), Complete(), Dispose() rollback
    IPreviewConduit.cs                      # PreviewItem (Add/Modify/Delete/Highlight), SetPreview(), Clear()
    ICadHost.cs                             # GetSnapshot(), ListLayers(), ListObjects(), InspectGeometry(), SelectObjects(), ZoomToObjects(), CaptureViewportBase64(), BeginTransaction()
    Bridge/
      UiBridgeEnvelope.cs                   # JSON serialization matching ui/src/bridge/protocol.ts
  MikiRhino.Plugin/
    MikiRhino.Plugin.csproj                 # net8.0-windows, EnableWindowsTargeting=true, TargetExt=.rhp, RhinoTarget=rh8|rh9 (RhinoCommon 8.11.24254.15001 default / 9.0.26132.12305-wip for rh9, ExcludeAssets=runtime)
    MikiRhinoPlugin.cs                      # PlugIn subclass + fresh GUIDs + panel registration
    Commands/
      MikiRhinoCommand.cs                   # "MikiRhino" command toggles dockable panel
    Host/
      RhinoTransactionScope.cs              # wraps RhinoDoc.BeginUndoRecord / EndUndoRecord safely
      RhinoPreviewConduit.cs                # Rhino.Display.DisplayConduit coloring Add(Green)/Modify(Amber)/Delete(Red)
      RhinoCadHost.cs                       # ICadHost implementation via RhinoCommon + active document serial guard
      InProcessCadTools.cs                  # IToolRegistry: get_scene_summary, list_layers, list_objects, get_selected_objects, inspect_geometry, select_objects, highlight_objects, capture_viewport, run_python_script
      RhinoPythonRunner.cs                  # explicit __rhino_doc__ injection; forbids scriptcontext.doc
    UI/
      MikiRhinoPanel.cs                     # Eto.Forms.Panel + WebView hosting embedded ui/dist/index.html + Bridge dispatcher
tests/
  MikiRhino.Host.Tests/
    MikiRhino.Host.Tests.csproj             # net8.0 -> xunit (tests abstractions, tool schemas, bridge & transaction state)
    TransactionLifecycleTests.cs
    PreviewConduitStateTests.cs
    UiBridgeSerializationTests.cs
    InProcessToolSchemaTests.cs
```

---

## 4. Technical & Safety Requirements

1. **Fresh Identity GUIDs**: Generate brand-new unique GUIDs for `MikiRhinoPlugin`, `MikiRhinoPanel`, and `MikiRhinoCommand` (do NOT reuse legacy `Magpie-Rhino` or `Miki-Rhino` 0.1.1 GUIDs so users can install side-by-side cleanly).
2. **Embedded UI Resource**: Embed `../../ui/dist/index.html` into `MikiRhino.Plugin.csproj` as an `<EmbeddedResource>` (with a graceful fallback diagnostic HTML message only if `dist/index.html` has not been built locally).
3. **Document Serial Guard**: Every `RhinoCadHost` operation and `RhinoPythonRunner` execution MUST verify `RhinoDoc.ActiveDoc?.RuntimeSerialNumber == expectedDocumentSerial` before reading or mutating geometry.
4. **Atomic Undo**: Every modifying tool invocation inside a modeling turn runs within an `ITransactionScope` mapped to `RhinoDoc.BeginUndoRecord`. Exceptions automatically end/abort cleanly without leaving dangling undo records.
5. **Explicit `__rhino_doc__` Binding**: `RhinoPythonRunner` injects `__rhino_doc__` into the execution scope and scans/warns or overrides `scriptcontext.doc` so scripts never mutate a background document.
6. **Cross-OS & Rhino 8/9 Dual-Target Buildability**:
   - `MikiRhino.Plugin.csproj` MUST set `<EnableWindowsTargeting>true</EnableWindowsTargeting>` so `dotnet build MikiRhino.sln -c Release` succeeds on Linux CI as well as Windows CI.
   - Define `<RhinoTarget Condition="'$(RhinoTarget)' == ''">rh8</RhinoTarget>` with conditional `RhinoCommon` package references (`ExcludeAssets="runtime"`):
     - `rh8` (default): `RhinoCommon` `8.11.24254.15001` (`net8.0-windows`, loads natively in both Rhino 8 SR11+ and Rhino 9)
     - `rh9`: `RhinoCommon` `9.0.26132.12305-wip` (`net8.0-windows`, Rhino 9 WIP native verification)
   - Avoid Rhino 9-only `RhinoCommon` APIs outside `#if RHINO9` guards so both `rh8` and `rh9` compile cleanly with zero warnings.

---

## 5. Required Automated Tests (`tests/MikiRhino.Host.Tests`)

1. `TransactionLifecycleTests`: verifies `ITransactionScope` commit vs dispose-without-commit rollback behavior using test doubles.
2. `PreviewConduitStateTests`: verifies preview diff state transitions (`SetPreview`, `Highlight`, `Clear`) and empty-state safety.
3. `UiBridgeSerializationTests`: verifies JSON round-trips for every `UiToHostRequest` and `HostToUiEvent` matching `ui/src/bridge/protocol.ts`, and asserts zero `apiKey` fields appear in `hydrated` payloads.
4. `InProcessToolSchemaTests`: validates JSON schemas and read-only annotations for all core `InProcessCadTools` definitions.

---

## 6. Definition of Done

```bash
cd ui && npm ci && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
All builds (`rh8` default and `rh9`) and tests pass cleanly with zero warnings.
