# Spec S6-01: Live Viewport Selection Chip & 3D Viewport Spatial HUD Annotations

**Status**: Ready for ChatGPT Cloud (Sprint 6 — Wave 1, parallel with `S6-02`)  
**Dependencies**: v0.2.0 `main`  
**Target PR Scope**: `src/MikiRhino.Host.Abstractions` (`SelectionSummary.cs`, `IPreviewConduit.cs`, `UiBridgeEnvelope.cs`), `src/MikiRhino.Plugin` (`RhinoCadHost.cs`, `RhinoPreviewConduit.cs`, `SyncToolsAdapter.cs`, `OpenBimToolsAdapter.cs`, `MikiRhinoPanel.cs`), `ui/` (`Composer.ts`, `protocol.ts`, `store.ts`, `i18n/*`), `tests/MikiRhino.Host.Tests/SelectionAndHudTests.cs`, `ui/tests/selectionChip.test.ts`.

---

## 1. Objective

Transform MikiRhino from a text-prompt panel into a live spatial copilot:
1. **Live Viewport Selection Chip**: Rhino viewport object selection syncs in real time (debounced ~150 ms) to a toggleable context chip above the prompt input box, automatically injecting selected object IDs/layers/types into `ModelingSession` when enabled.
2. **3D Viewport Spatial HUD Annotations**: Extend `IPreviewConduit` and `RhinoPreviewConduit` to draw crisp screen-space 2D callout pills (`HudCallout`) at 3D world anchors and a top-left `HudBanner` (`Preview: +N / ~M / -K`), wired directly into `/sync` WWR violations and `/openbim` spatial review failures.

---

## 2. Out of Scope

- Do NOT implement OSM site context (`S6-02`) or canvas markup / inline sliders (`S6-03`).
- Do NOT break existing `IPreviewConduit` callers (`SetPreview`, `Highlight`, `Clear` signatures must remain intact).

---

## 3. Exact Requirements & Contracts

### 3.1 Live Selection Sync (`Host.Abstractions` + `Plugin` + `ui/`)
- New `src/MikiRhino.Host.Abstractions/SelectionSummary.cs`:
  ```csharp
  public sealed record SelectionSummary(
      int Count,
      IReadOnlyList<Guid> ObjectIds,      // capped at 64 items
      bool Truncated,
      IReadOnlyDictionary<string, int> GeometryCountsByType,
      IReadOnlyList<string> LayerNames,
      double[]? BoundingBoxMinMaxM = null // [minX, minY, minZ, maxX, maxY, maxZ] or null
  );
  ```
- Extend `src/MikiRhino.Host.Abstractions/Bridge/UiBridgeEnvelope.cs`:
  - Add `SelectionSummary? Selection = null` to `HydratedEvent`.
  - Add `SelectionChangedEvent(SelectionSummary Selection) : HostToUiEvent` mapped under `Events["selectionChanged"]`.
  - Add `IncludeSelection` (`bool`, default `true`) optional field on `SendPromptRequest` (compatible with existing 3-arg callers).
- In `RhinoCadHost.cs` & `MikiRhinoPanel.cs`:
  - Subscribe to `RhinoDoc.SelectObjects`, `RhinoDoc.DeselectObjects`, and `RhinoDoc.DeselectAllObjects` with ~150 ms UI-thread debounce and strict `DocumentSerial` guard.
  - When `SendPromptRequest.IncludeSelection` is `true` and `Selection.Count > 0`, prepend a compact structured selection summary block to the prompt context sent to `ModelingSession`.
- In `ui/`:
  - Mirror `SelectionSummary`, `selectionChanged`, and `includeSelection` in `src/bridge/protocol.ts` and `src/state/store.ts`.
  - Render a clickable **Live Selection Chip** in `src/components/Composer.ts` (e.g. `Selected: 4 objects · 2 Extrusion, 2 Brep · Facade`) with toggle include/exclude button and clear/focus action, plus `en` & `zh-CN` i18n keys.

### 3.2 3D Viewport Spatial HUD (`IPreviewConduit` + `RhinoPreviewConduit`)
- Extend `src/MikiRhino.Host.Abstractions/IPreviewConduit.cs`:
  ```csharp
  public enum HudSeverity { Info, Warning, Error, Success }
  public sealed record HudPoint3D(double X, double Y, double Z);
  public sealed record HudCallout(Guid? ObjectId, HudPoint3D AnchorM, string Label, HudSeverity Severity = HudSeverity.Info);
  ```
- Add to `IPreviewConduit` and `PreviewState`:
  - `IReadOnlyList<HudCallout> Callouts { get; }`
  - `string? Banner { get; }`
  - `void SetCallouts(IEnumerable<HudCallout> callouts);` (validates non-null, non-empty `Label` <= 120 chars, finite coordinates)
  - `void SetBanner(string? banner);`
  - `Clear()` clears `Items`, `Callouts`, and `Banner`.
- In `src/MikiRhino.Plugin/Host/RhinoPreviewConduit.cs`:
  - Override `DrawForeground(DrawEventArgs e)`:
    - Render top-left `Banner` pill if non-empty (e.g. `Preview: +4 / ~1 / -0`).
    - Project each `HudCallout.AnchorM` from model units to world/screen (`e.Viewport.WorldToClient(...)`), draw severity-colored pill + crisp `Draw2dText` label + anchor dot (capping visible HUD labels gracefully to avoid screen clutter, e.g. max 24).
- Wire into adapters:
  - `SyncToolsAdapter` (`sync_compute_wwr` when highlighting violations): emit `HudCallout` per violating orientation/object (e.g. `East: WWR 58% (>45%)`, `HudSeverity.Error`).
  - `OpenBimToolsAdapter` (`openbim_review_spatial` when failing elements exist): emit `HudCallout`s on failing doors/spaces (e.g. `D-04: 0.52m (<0.60m)`).

### 3.3 Required Tests
- `tests/MikiRhino.Host.Tests/SelectionAndHudTests.cs`:
  - `SelectionSummary` caps > 64 IDs and sets `Truncated = true`.
  - `PreviewState` validates `HudCallout` finite coords & label length; `Clear()` resets items, callouts, and banner.
  - `UiBridgeCodec` round-trips `SelectionChangedEvent` and `SendPromptRequest` (`includeSelection`).
- `ui/tests/selectionChip.test.ts`:
  - Store updates `selection` on `selectionChanged` & `hydrated`.
  - `Composer` renders selection chip when `count > 0`, hides when `0`, toggles `includeSelection` cleanly, and `i18n.test.ts` remains 100% synced.

---

## 4. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Zero warnings, zero errors, all `.NET` & `Vitest` tests passing.
