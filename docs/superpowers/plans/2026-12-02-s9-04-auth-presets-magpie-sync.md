# S9-04 Implementation Plan

> **For agentic workers:** Use the supplied S9-04 execution request; implementation is authorized. Work concurrently only on disjoint files and integrate one PR.

**Goal:** Make provider connection, native authorization and Magpie following usable from Settings.

**Architecture:** Core owns nonsecret configuration and URL policy. Providers owns bounded discovery and OAuth credentials. The plugin resolves each turn's endpoint and supplies credentials to the existing router/session through a native credential coordinator. The closed WebView protocol projects status only.

**Tech Stack:** .NET 8, existing `ISecretStore`, TypeScript/Vite/Vitest, existing PowerShell release gates.

**Spec:** `docs/specs/S9-04-auth-presets-magpie-sync.md` and the user's exact preset matrix.

## Global constraints

- No new runtime dependencies; retain dependency direction and existing CAD transaction boundaries.
- Never serialize secrets into settings, events, error messages or diagnostic text.
- Read Magpie only from bounded regular files and literal HTTP loopback endpoints.
- OAuth uses registered public clients, HTTPS endpoints, S256 and single-use loopback callbacks.
- One PR, both Rhino targets and both CI platforms; UI gzip below 70000 bytes.

## Review focus

- Magpie rotation/disconnection between turns must replace or reject the complete endpoint/key/model tuple.
- A manual credential override and OAuth logout must not silently select another authorization path.
- Changed OAuth configuration or API origin must not receive an existing token.
- Late discovery and login responses must not overwrite newer settings or survive disposal.
- Provider response metadata may reflect credentials; sanitize before model IDs or labels cross the bridge.

## Tasks

- [x] Add reader/startup helper and authenticated Magpie discovery with path, size, SSRF and leakage tests.
- [x] Add PKCE engine and token store with actual loopback mock authorization, expiry, refresh and logout tests.
- [x] Add preset metadata and grouped Settings quick-entry UI with bridge projection and write-only input tests.
- [x] Integrate native credential resolution, OAuth lifecycle, external URL policy and safe model discovery; test rotation and binding.
- [x] Run the complete release/packaging gates and review the aggregate diff.
- [ ] Open the requested PR, read Ubuntu/Windows/PS5.1 CI results for its final commit and record the evidenced results in the PR.
