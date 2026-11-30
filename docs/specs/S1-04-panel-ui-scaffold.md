# Spec S1-04: Modern Embedded Panel UI (Vite + TypeScript + i18n + Slash Commands)

**Status**: Ready for ChatGPT Cloud NOW (Wave 1 — completely independent of `.NET`!)  
**Dependencies**: None  
**Target PR Scope**: `ui/` directory only (Vite + TypeScript + Vitest + single-file HTML build).

---

## 1. Objective

Replace the legacy monolithic 1768-line `panel.html` with a clean, modular, testable **Vite + TypeScript** frontend that compiles down to a single self-contained `ui/dist/index.html` (via `vite-plugin-singlefile`) suitable for embedding directly inside Rhino's Eto `WebView`.

---

## 2. Out of Scope (Do NOT Implement Here)

- Do NOT create or modify any `.cs`, `.csproj`, or `.sln` files.
- Do NOT introduce heavy frontend frameworks (no React/Next/Angular runtime bloat) unless strictly necessary — clean modular TypeScript + lightweight DOM/Web Components keeps the embedded Rhino WebView bundle fast (<150 KB gzipped) and dependency-minimal (MIT-licensed deps only).

---

## 3. Exact File Layout

### Pinned Verified Dependencies (`ui/package.json`)
Use exact pinned MIT/ISC-compatible versions verified under Node 22 (no `^` or `~` ranges), and commit the generated `ui/package-lock.json` so `npm ci` is deterministic:

```json
{
  "name": "mikirhino-ui",
  "version": "0.1.0",
  "private": true,
  "type": "module",
  "engines": {
    "node": ">=22.0.0 <23.0.0"
  },
  "scripts": {
    "dev": "vite",
    "build": "tsc --noEmit && vite build",
    "test": "vitest run",
    "typecheck": "tsc --noEmit"
  },
  "devDependencies": {
    "@types/node": "22.19.1",
    "jsdom": "26.1.0",
    "typescript": "5.9.3",
    "vite": "6.4.6",
    "vite-plugin-singlefile": "2.3.4",
    "vitest": "3.2.7"
  }
}
```

```text
ui/
  package.json                              # pinned scripts & Node 22 devDependencies above
  package-lock.json                         # committed lockfile for deterministic npm ci
  tsconfig.json
  vite.config.ts                            # uses vite-plugin-singlefile -> dist/index.html
  vitest.config.ts
  index.html
  src/
    main.ts                                 # app mount & bridge initialization
    styles/
      theme.css                             # Rhino-friendly dark/light CSS variables, compact dockable layout
    i18n/
      types.ts                              # strongly typed TranslationKey union
      en.ts                                 # default English dictionary
      zh-CN.ts                              # Simplified Chinese dictionary
      index.ts                              # t(key, vars?) + locale switcher
    bridge/
      protocol.ts                           # typed HostToUiEvent & UiToHostRequest union contracts
      hostBridge.ts                         # WebView2/WebKit postMessage adapter + standalone browser mock bridge
    state/
      store.ts                              # pure reducer/store for messages, streaming, plan, approvals, diffs, meter, settings
    components/
      HeaderBar.ts                          # provider/model selector, locale toggle (EN/中文), settings button, new chat
      ChatTimeline.ts                       # streaming markdown messages, collapsible tool cards, error banners
      PlanAndApprovalCard.ts                # workflow steps + Preview/Apply/Reject approval card + YOLO toggle
      DiffInspector.ts                      # clickable Created/Modified/Deleted object IDs -> sends focusObject(id)
      MeterFooter.ts                        # live input/output/cached tokens, wall ms, call count
      Composer.ts                           # prompt textarea, /slash command autocomplete popover, send/stop
      SettingsModal.ts                      # provider kind, baseUrl, modelId, write-only secret input (NEVER displays/stores raw key)
  tests/
    i18n.test.ts                            # asserts en and zh-CN have 100% identical key sets & non-empty values
    store.test.ts                           # tests streaming deltas, approval resolution, diff tracking, meter updates
    slashCommands.test.ts                   # tests /sync, /drawing, /grasshopper, /audit filtering & selection
    settingsSecurity.test.ts                # asserts API key input is write-only and never retained in store state
```

---

## 4. Host <-> UI Bridge Contract (`src/bridge/protocol.ts`)

Keep this contract crystal clear so `S1-05` (`MikiRhino.Plugin`) binds cleanly to it:

- **UI -> Host (`UiToHostRequest`)**:
  - `ready`
  - `sendPrompt` (`{ text: string, slashCommand?: string, architecturalMode: boolean }`)
  - `stopRun`
  - `newChat`
  - `setExecutionMode` (`{ yolo: boolean }`)
  - `resolveApproval` (`{ approvalId: string, approved: boolean, mode?: "preview" | "apply" }`)
  - `focusObject` (`{ objectId: string }`)
  - `previewDiff` (`{ enabled: boolean }`)
  - `saveSettings` (`{ providerKind: string, baseUrl: string, modelId: string, apiKey?: string, locale: "en" | "zh-CN" }`)
  - `refreshModels`

- **Host -> UI (`HostToUiEvent`)**:
  - `hydrated` (`{ locale, settingsSummary /* NO apiKey! */, models, skills, yolo, documentName, units }`)
  - `streamDelta` (`{ messageId, textDelta }`)
  - `messageCommitted` (`{ message }`)
  - `toolActivity` (`{ toolCallId, name, status: "running" | "done" | "error", summary }`)
  - `approvalRequested` (`{ approvalId, kind, title, description, nonBypassable: boolean }`)
  - `diffUpdated` (`{ created: DiffItem[], modified: DiffItem[], deleted: DiffItem[] }`)
  - `metricsUpdated` (`{ inputTokens, outputTokens, cachedInputTokens, callsWithUsage, callsWithoutUsage, wallTimeMs }`)
  - `runStateChanged` (`{ busy: boolean, outcome?: string }`)

---

## 5. UX & Security Requirements

1. **Zero Credential Exposure**: `SettingsSummary` received from host ONLY contains `hasApiKey: boolean`, `maskedKeyHint` (optional), `providerKind`, `baseUrl`, `modelId`. When the user types an API key in `SettingsModal`, clear the password input immediately after dispatching `saveSettings` and never persist it in `localStorage` or store state.
2. **Bilingual Parity**: Default locale is `en`; one-click toggle switches to `zh-CN` dynamically without reloading.
3. **Slash Command Palette**: Typing `/` in `Composer` opens a keyboard-navigable (`ArrowUp`/`ArrowDown`/`Enter`/`Escape`) autocomplete menu populated from `skills` (including `/sync`, `/drawing`, `/grasshopper`, `/audit`).
4. **Standalone Browser Preview**: Running `npm run dev` in `ui/` must work cleanly in a normal browser using the built-in mock bridge so UI can be visually tested outside Rhino.

---

## 6. Definition of Done

```bash
cd ui
npm ci
npm run typecheck
npm test
npm run build
```
Confirm `ui/dist/index.html` is generated as a self-contained single HTML file and all Vitest checks pass.
