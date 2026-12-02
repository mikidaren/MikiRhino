# Default Rhino toolbar implementation plan

**Goal:** Install a branded four-button toolbar with first-run visibility and
an explicit restore command in Rhino 8/9.

**Architecture:** Follow the existing Rhino plugin, atomic settings store,
embedded resource and PowerShell packaging boundaries. Native UI calls remain
in the plugin; portable tests exercise resource contracts and persistence.

**Spec:** [S9-05](../../specs/S9-05-default-rhino-toolbar.md), supplied and
authorized by the user. Implement continuously in one feature branch/PR.

## Global constraints

- Source/output name: `MikiRhino.Plugin.rui`; default group: `MikiRhino`.
- Exact four macros and bilingual tooltips from S9-05; no new runtime packages.
- Rhino 8.20+ / Rhino 9; current reference SDKs remain unchanged.
- Zero build warnings/errors; PowerShell 5.1 and 7 compatibility.
- No model, geometry, OAuth or other unrelated behavior changes.

## Tasks

- [x] Assets: validate official RUI examples; add self-contained SVG/bitmap
  toolbar, embedded panel ICO/SVG, copy rules and resource-contract tests.
- [x] Bootstrap: test old settings and success/failure paths; implement
  nonblocking startup, explicit restore, safe icon registration and monotonic
  persistence of the one-time flag.
- [x] Packaging: include/check the RUI in both target stages and archives;
  exercise missing/tampered files and wire real Windows Yak checks into CI.
- [x] Verify: run both Release targets, full .NET/Vitest/build/package gates;
  independently review the complete diff; resolve material findings.
- [ ] Deliver: create one clean PR, wait for Ubuntu/Windows CI, report exact
  commit/test totals and the native Rhino acceptance items.

## Review focus

1. A stale panel snapshot must not clear a successful initialization flag.
2. Missing or malformed assets must not break plugin startup or mark success.
3. User-closed toolbars must remain closed on later startup.
4. Image identities and alternate-size bitmap references must agree with
   Rhino's supported schema, including dark-theme and high-DPI assets.
5. Both ZIP and real Yak archives must contain the exact checksummed RUI.
