# Spec S4-03: Commercial Panel UI Upgrade (Markdown Tables, Lightbox, Skills Drawer, Session History & Undo)

**Status**: Ready for ChatGPT Cloud (Sprint 4 — Wave 1, parallel with `S4-01`, `S4-02`, `S4-04`)  
**Dependencies**: Milestone 3 merged on `main`  
**Target PR Scope**: `ui/`, `src/MikiRhino.Host.Abstractions/Bridge/UiBridgeEnvelope.cs`, `src/MikiRhino.Plugin/UI/MikiRhinoPanel.cs` (add `undoLastTurn`, `reloadSkills`, sanitized per-doc summary persistence), `tests/MikiRhino.Host.Tests/UiBridgeSerializationTests.cs`.

---

## 1. Objective

Elevate MikiRhino's embedded UI to commercial-grade polish rivaling Reer Desktop & Cursor while keeping the single-file bundle fast, lightweight (< 200 KB gzipped), and 100% MIT:
1. **Rich XSS-Safe Markdown & Table Rendering**: Render structured headings, bullet lists, GFA/WWR/OpenBIM Markdown tables, and fenced code blocks with language tags + 1-click Copy buttons cleanly via safe DOM creation (ZERO raw `innerHTML` injection of untrusted text!).
2. **Viewport Image Lightbox**: Display captured viewport thumbnails inline in tool/chat cards; clicking opens an inspectable lightbox overlay (`Escape` or backdrop click closes).
3. **Skills Explorer Drawer**: Slide-over drawer showing all loaded Miki Skills (`BuiltIn`, `UserGlobal`, `ProjectLocal` scope badges, description, click-to-insert `/slashCommand`, and a `Reload Skills` button).
4. **1-Click Undo Last Turn & Sanitized Per-Document Session History**:
   - Add `undoLastTurn` (`UiToHostRequest`) button when the last completed turn made geometry changes (`canUndoLastTurn: boolean` in `RunStateChangedEvent` / `HydratedEvent`), safely calling `RhinoDoc.Undo()` in `MikiRhinoPanel` only when the document serial & last undo record match.
   - Add `reloadSkills` (`UiToHostRequest`) triggering live `ReloadSkills` + re-hydrating `skills`.
   - Persist sanitized per-document conversation summaries (role + truncated text only — **NEVER API keys, raw secrets, or large base64 images**) in `%APPDATA%\MikiRhino\sessions\` and restore on document reopen.

---

## 2. Out of Scope

- Do NOT install React, Angular, Vue, or any non-MIT runtime UI framework.
- Do NOT render untrusted HTML via `innerHTML` or weaken the WebView CSP header in `MikiRhinoPanel.cs`.

---

## 3. Exact Additions & File Updates

```text
ui/src/
  rendering/
    safeMarkdown.ts                         # Pure DOM / AST-lite renderer: headings, lists, GFM tables, fenced code blocks + copy button, inline code/bold (XSS-safe!)
  components/
    LightboxModal.ts                        # Zoomable image modal for viewport captures
    SkillsDrawer.ts                         # Slide-over Miki Skills explorer + Reload button + scope badges
    ChatTimeline.ts                         # Uses safeMarkdown.ts + inline image thumbnails opening LightboxModal
    HeaderBar.ts                            # Adds Skills drawer toggle + 1-click Undo Last Turn button
  bridge/protocol.ts                        # Adds undoLastTurn, reloadSkills requests; canUndoLastTurn & sessionSummary fields
  state/store.ts                            # Lightbox, SkillsDrawer open state, canUndoLastTurn, restored session notices
  i18n/types.ts, en.ts, zh-CN.ts            # Full bilingual parity for all new labels
ui/tests/
  safeMarkdown.test.ts                      # Verifies tables, fenced code, and <script>/onerror XSS payload escaping
  uxFeatures.test.ts                        # Verifies Lightbox, SkillsDrawer, undoLastTurn & reloadSkills dispatch
```

And matching C# updates in:
- `src/MikiRhino.Host.Abstractions/Bridge/UiBridgeEnvelope.cs`
- `src/MikiRhino.Plugin/UI/MikiRhinoPanel.cs` (+ `SessionHistoryStore` in `MikiRhino.Plugin` or `MikiRhino.Core` with unit tests verifying zero secrets/images persisted!)
- `tests/MikiRhino.Host.Tests/UiBridgeSerializationTests.cs`

---

## 4. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9
```
Confirm `ui/dist/index.html` stays < 200 KB gzipped, all Vitest + .NET tests pass, and `rh8`/`rh9` build with 0 warnings.
