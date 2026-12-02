# S10-01 — Reliable panel, automatic Magpie connection and minimal UI

## Authorized scope

Implement the product work order on `87a74933b8283cd08d61d140f467524a4aad55b1`
in `feat/s10-01-fix-white-screen-zero-config-minimal-ui`, delivered as one PR.

## Panel loading

- Allow only host-authorized initial `about:blank` or matching `data:text/html`
  documents. Block external URLs, subsequent navigation, frames, popups and downloads.
- Resolve a direct WebView2 or one wrapped by WPF Decorator/ContentControl.
- Recover a LoadHtml call made before CoreWebView2 initialization with one guarded
  reload when the document/ready handshake has not completed.
- Match the WebView background to light/dark appearance. Missing runtime or failed
  initialization must produce a visible bilingual native error.
- Build a single inline classic IIFE after `#app`, without `crossorigin` or external
  resources. CSP permits inline script/style while denying network, frames and forms.
- Display a generic bilingual fallback on frontend errors; never expose error payloads.

## Automatic connection

- Preserve valid manually configured non-Magpie providers.
- Read the local Magpie connection file automatically during initialization, ready
  and before sending a prompt; keep secrets native and follow connection changes.
- If no file exists, probe local Magpie gateways asynchronously within 1.5 seconds.
  Require usable models before connecting; select the first model or route group.
- Default MCP bridge startup to true; preserve and persist an explicit false.
- Never send API keys or bridge tokens to WebView or write them to settings/logs.

## Product surface

- One toolbar button, `! _MikiRhino`; developer commands remain callable.
- Missing Rhino toolbar group uses only `_-ShowToolbar "MikiRhino"` with echo false.
  Never call the modal `_-Toolbar` command.
- Single-row header: name, chat/GH, current model, new chat, settings, contextual undo.
- Empty chat: one welcome line and three architectural prompt chips.
- Default-hide meters, constraints, diff and plan details. Keep required approvals
  visible and tool activity collapsed. Preserve all safety and transaction invariants.
- Composer: text plus markup, skills, parametric mode and send/stop controls.
- Settings: automatic Magpie/model or platform/key/model/save, appearance and language.
- A closed Advanced disclosure contains custom URL/model, OAuth, MCP controls and
  developer/architectural-mode preferences. Defaults follow system appearance/language;
  architectural mode is enabled and developer details disabled.

## Acceptance

- Navigation/bootstrap, embedded bundle, discovery, persistence, toolbar and UI
  behavioral regressions; existing core interactions remain covered.
- Both rh8/rh9 Release builds and all .NET tests; zero warnings/errors.
- All Vitest tests; single-file UI gzip strictly below 70 KB.
- Packaging checks and Ubuntu/Windows CI, including Windows PowerShell 5.1.
- Final delivery is the requested compact evidence table; no merge is authorized.
