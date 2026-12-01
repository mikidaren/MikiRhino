# Spec S9-02: Apple Liquid Glass UI & Tri-Mode Adaptive Theme

**Status**: Ready to Execute (Sprint 9 — Wave 1, parallel with `S9-01` & `S9-03`)  
**Branch**: `feat/s9-02-apple-liquid-glass-ui` (base: `main`)  
**Dependencies**: Merged Sprint 8 (`ui/` single-file bundle)  
**Target PR Scope**:
- `src/MikiRhino.Core/Configuration/WorkspaceSettings.cs` (additive `string Theme = "system"`)
- `src/MikiRhino.Host.Abstractions/Bridge/UiBridgeEnvelope.cs` (additive optional `Theme` on `SaveSettingsRequest` & `HydratedEvent`, defaulting `"system"`)
- `src/MikiRhino.Plugin/UI/MikiRhinoPanel.cs` (additive persist/hydrate `Theme`)
- `ui/` (`src/styles/theme.css`, `src/styles/themeEngine.ts` [new], `src/components/HeaderBar.ts`, `src/components/SettingsModal.ts`, `src/main.ts`, `src/bridge/protocol.ts`, `src/bridge/hostBridge.ts`, `src/state/store.ts`, `src/i18n/en.ts`, `src/i18n/zh-CN.ts`, `tests/liquidGlassTheme.test.ts`)
- `tests/MikiRhino.Host.Tests/ThemePreferenceBridgeTests.cs`

---

## 1. Objective

Transform MikiRhino's embedded Rhino panel into a flagship **Apple Liquid Glass** architectural interface (macOS Tahoe / iOS 26 aesthetic) that visually eclipses commercial AEC tools while remaining blazing fast, strictly accessible, and lightweight (`dist/index.html` gzip `< 70 KB`):
1. **Tri-Mode Adaptive Theme (`System` default / `Light Frost` 浅色冰玻璃 / `Dark Glass` 深色液态玻璃)**: automatically follows OS/Rhino `prefers-color-scheme` and lets architects toggle instantaneously from `HeaderBar` or persist in `SettingsModal`.
2. **True Multi-Layer Frosted Refraction Aesthetics**: studio-grade ambient mesh gradient behind translucent frosted glass containers (`backdrop-filter: blur(22px) saturate(180%)`), 1px specular hairline edge highlights, floating glass pill navigation (`Chat | GH Workbench`), and tactile glossy sliders/chips.
3. **Zero Bloat & Full Accessibility**: pure CSS custom properties + vanilla TypeScript (zero UI/icon npm dependencies), WCAG AA contrast in both Light Frost & Dark Glass, and automatic fallbacks for `prefers-reduced-transparency` and `prefers-reduced-motion`.

---

## 2. Out of Scope & Architectural Redlines

- **ZERO third-party CSS frameworks or icon packs** (no Tailwind, Radix, Fluent UI, Lucide). Pure handcrafted CSS inside `ui/src/styles/theme.css` + tiny `themeEngine.ts`.
- **Single-File UI Budget**: `ui/dist/index.html` gzip MUST remain **`< 70 KB`** (far under the 200 KB gate).
- **Backwards-Compatible Bridge**: `Theme` on `SaveSettingsRequest` & `HydratedEvent` MUST be **optional** in `UiBridgeCodec` (`Optional("theme", ...)`) so existing tests omitting `"theme"` continue passing unchanged, while valid values `"system" | "light" | "dark"` round-trip cleanly and invalid values are rejected.
- **Minimal Conflict Discipline**: Keep shared edits to `WorkspaceSettings.cs`, `UiBridgeEnvelope.cs`, `MikiRhinoPanel.cs`, `SettingsModal.ts`, `protocol.ts`, `hostBridge.ts`, `store.ts`, `en.ts`, `zh-CN.ts` strictly additive.

---

## 3. Exact Design & Protocol Contracts

### 3.1 Theme Preference Plumbing (`"system" | "light" | "dark"`)
- **`WorkspaceSettings.cs`**: add `public string Theme { get; init; } = "system";` (validated to `"system"`, `"light"`, or `"dark"`, normalizing unknown legacy values safely to `"system"`).
- **`UiBridgeEnvelope.cs` & `ui/src/bridge/protocol.ts`**:
  - Add `ThemePreference = 'system' | 'light' | 'dark'`.
  - Add optional `string? Theme = null` on `SaveSettingsRequest` & `HydratedEvent` (validated when present against `"system" | "light" | "dark"`).
  - Add additive `setThemePreference` request (`{ theme: 'system' | 'light' | 'dark' }`) so clicking the quick theme pill in `HeaderBar` persists immediately without needing to open `SettingsModal`.
- **`themeEngine.ts`**:
  - Resolves `themePreference` against `window.matchMedia?.('(prefers-color-scheme: dark)').matches`:
    - sets `data-theme-pref="system|light|dark"` and `data-resolved-theme="light|dark"` on `document.documentElement`;
    - subscribes cleanly to `matchMedia.addEventListener('change', ...)` and disposes listener cleanly on unmount!

### 3.2 Apple Liquid Glass Visual System (`ui/src/styles/theme.css`)
Define complete CSS token palettes for `:root[data-resolved-theme="light"]` (**Light Frost / 浅色冰玻璃**) and `:root[data-resolved-theme="dark"]` (**Dark Glass / 深色液态玻璃**):
1. **Ambient Studio Refraction Layer (`.app-shell::before`)**:
   - **Light Frost**: luminous alabaster base (`#f2f5f9`) with soft diagonal radial light pools (glacial cyan mist + warm ivory studio glow) giving translucent panels rich physical depth without distracting from text;
   - **Dark Glass**: deep architectural charcoal-obsidian (`#0d1114`) with subtle emerald-slate & cool indigo ambient light pools matching Rhino dark themes.
2. **Frosted Glass Card & Panel Materials**:
   - Glass surface tokens (`--glass-bg`, `--glass-bg-elevated`, `--glass-blur: blur(22px) saturate(180%)`, `--glass-border`, `--glass-specular: inset 0 1px 0 ...`, `--glass-shadow`);
   - Applied cleanly across `.header-bar`, `.inspector`, `.composer`, `.message-user .message-body`, `.tool-card`, `.approval-card`, `.gh-workbench-card`, `.option-card`, `.skills-drawer`, `.settings-dialog`, `.markup-dialog`, and `.constraints-pinboard`.
3. **Liquid Pill Navigation, Chips & Tactile Controls**:
   - Segmented `Chat | GH Workbench` control styled as a frosted pill track with elevated specular active capsule;
   - Prompt toggles (`Architectural`, `Parametric`, `Selection`, `Theme`) styled as subtle translucent pill chips with crisp active glow;
   - Custom styled range sliders (`InlineSliderCard`, `GhWorkbenchView`) with frosted pill rail + luminous specular thumb.
4. **WCAG AA Contrast & Reduced-Effects Accessibility**:
   - Light Frost foreground text `#14191f` on `>= 72%` milky frost ensures crisp contrast (`> 7:1`); Dark Glass foreground `#eef2f0` on dark smoked glass ensures `> 8:1` contrast;
   - `@media (prefers-reduced-transparency: reduce)` raises glass background opacity to `>= 0.96` and disables `backdrop-filter`;
   - `@media (prefers-reduced-motion: reduce)` disables all CSS transitions/animations cleanly.

### 3.3 Quick Theme Switcher (`HeaderBar.ts` & `SettingsModal.ts`)
- **`HeaderBar.ts`**: compact accessible segmented/cycle button (`System` / `Light Frost` / `Dark Glass`) with localized tooltip & `aria-label`, updating `store` immediately + dispatching `setThemePreference`.
- **`SettingsModal.ts`**: adds matching Theme selector synced with `state.theme`.
- Complete `en.ts` & `zh-CN.ts` localization (`"System"`, `"Light Frost"`, `"Dark Glass"` / `"跟随系统"`, `"浅色冰玻璃"`, `"深色液态玻璃"`), 100% key parity.

---

## 4. Required Automated Tests

1. `tests/MikiRhino.Host.Tests/ThemePreferenceBridgeTests.cs`:
   - `UiBridgeCodec` round-trips `HydratedEvent`, `SaveSettingsRequest`, and `SetThemePreferenceRequest` with `"system"`, `"light"`, `"dark"`;
   - Legacy `HydratedEvent` / `SaveSettingsRequest` JSON without `"theme"` still parses cleanly; invalid `"neon"` theme is rejected;
   - `WorkspaceSettings` serialization preserves `Theme` and handles omitted field safely.
2. `ui/tests/liquidGlassTheme.test.ts` & `i18n.test.ts`:
   - `themeEngine` resolves `"system"` dynamically from mocked `matchMedia` (`dark` vs `light`) and reacts to live `change` events; explicit `"light"` / `"dark"` overrides `matchMedia`;
   - `HeaderBar` cycles/selects theme cleanly and dispatches `setThemePreference`;
   - `theme.css` preserves `@media (prefers-reduced-transparency: reduce)` and `@media (prefers-reduced-motion: reduce)` guards;
   - 100% `en`/`zh-CN` key parity and `dist/index.html` gzip `< 70 KB`.

---

## 5. Definition of Done

```bash
cd ui && npm ci && npm run typecheck && npm test && npm run build && cd ..
dotnet restore MikiRhino.sln
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh8 --no-restore
dotnet build MikiRhino.sln -c Release -p:RhinoTarget=rh9 --no-restore
dotnet test MikiRhino.sln -c Release --no-build --verbosity normal
```
Zero warnings, zero errors on `rh8` & `rh9`, Ubuntu + Windows CI green, single-file `dist/index.html` gzip `< 70 KB`.
