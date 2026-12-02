# S10-01 implementation plan

**Goal:** Make the Rhino panel load reliably and provide immediate modeling access
through Magpie with a minimal default interface.

**Architecture:** Keep navigation/bootstrap in the native panel, connection discovery
in Providers, persisted nonsecret preferences in Core and the closed bridge contract,
and presentation in the existing TypeScript UI. Preserve host/agent safety boundaries.

**Tech stack:** .NET 8, Rhino 8/9, Eto/WebView2, TypeScript, Vite, Vitest, xUnit.

**Spec:** `docs/specs/S10-01-zero-config-minimal-panel.md`.

## Global constraints

- One authorized branch and PR, based on `87a7493`.
- No secret-bearing settings or frontend events. No ambient proxy or redirects.
- No unrelated geometry/workflow changes; preserve explicit approval and undo gates.
- UI gzip <70 KB; rh8/rh9 Release zero warnings/errors and both CI platforms.

## Tasks and ownership

1. Native WebView loading: `UI/NativeWebViewChannel.cs`, focused panel lifecycle
   methods and independently testable loading/navigation helpers. Prove exact host
   document admission, secondary/frame rejection, guarded retry and visible failure.
2. Magpie: Providers discovery/access coordinator, panel authentication/bridge partials,
   WorkspaceSettings and focused tests. Prove absent-file bounded probing, file-first
   connection, manual credential preservation, rotation and explicit-false persistence.
3. UI: existing components/styles/store/i18n, `index.html`, `main.ts`, Vite build and
   Vitest. Prove default minimal rendering, hidden advanced controls, approvals,
   settings save/cancel, IIFE execution and safe exception fallback.
4. Integration: `ToolbarDisplayPolicy.cs`, RUI and asset/policy tests; bridge preference
   records/validation and panel hydration/save; update product documentation and
   packaged single-button assertions. One root integrator handles these files.
5. Verify: run focused regressions before/after each fix. Then run
   `scripts/verify-release.ps1` and `scripts/test-packaging.ps1`, inspect the rendered
   UI, review the complete diff, push and create one PR, and await required CI.

## Review focus

- Runtime missing before WebView construction and document ready before core callback.
- Same-origin about/data secondary navigation and attacker-supplied data HTML.
- Existing explicit false preferences and valid custom provider credentials.
- File/model/credential rotation during an active conversation and pending request.
- Narrow Rhino panel, dark/light contrast, anonymous-origin storage and hidden controls
  retaining keyboard accessibility only when revealed.

Implementation and acceptance are already authorized by the user's work order.
