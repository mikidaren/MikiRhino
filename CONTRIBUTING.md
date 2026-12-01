# Contributing to MikiRhino

Contributions start with a specification and finish with reproducible evidence. Read [AGENTS.md](AGENTS.md), the relevant [implementation spec](docs/specs/), and the [five-layer architecture](docs/ARCHITECTURE.md) before changing code. Workflow, metering, and geometry changes must also preserve the [legacy invariants](docs/reference/legacy-invariants.md).

## Choose a focused change

Keep one specification per pull request and stay within its declared files and contracts. Explain the user problem, the resulting behavior, and any remaining limits. Discuss changes to dependency direction or public contracts in the specification before implementation. A useful bug report includes the commit/package version, Rhino version, OS, minimal steps, expected/actual results, and sanitized diagnostics. Report vulnerabilities through [SECURITY.md](SECURITY.md).

Preserve explicit document binding, synchronous atomic CAD transactions, mandatory readback, secret isolation, and non-bypassable design-basis/destructive approvals. Keep user-facing strings in the English and Simplified Chinese localization catalogs. Avoid unrelated refactors or generated build output in a PR.

## Development prerequisites

| Platform | Requirements and scope |
|---|---|
| Windows | .NET 8 SDK, Node.js 22, Windows PowerShell 5.1 or PowerShell 7+. Rhino 8.21+ and/or Rhino 9 for native validation of their respective packages. |
| Ubuntu | .NET 8 SDK, Node.js 22, PowerShell 7+. Builds and portable tests work without Rhino; native host verification requires Windows. |

The default SDK target is `rh8` (`RhinoCommon 8.21.25188.17001`); `-p:RhinoTarget=rh9` selects `9.0.26300.9401`. The plugin is `net8.0-windows` with Windows targeting enabled. Rhino's SDK assemblies are reference-only and must not be shipped in the package.

## Local build and tests

Run from a checkout root. These commands work in Windows PowerShell and Ubuntu shells:

```sh
cd ui
npm ci
npm run typecheck
npm test
npm run build
cd ..
dotnet restore MikiRhino.sln -m:1
dotnet build MikiRhino.sln -m:1 -c Release --no-restore -warnaserror
dotnet test MikiRhino.sln -m:1 -c Release --no-build --verbosity normal
```

Build the UI before the plugin so the embedded panel comes from current source. For the full required release check, run both scripts; `verify-release.ps1` restores, builds with warnings as errors, and tests **both** Rhino SDK targets. It also checks dependency licenses, embedded UI identity/size, and six offline benchmark cases.

Windows, using stock PowerShell 5.1:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-packaging.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-release.ps1
```

Ubuntu or Windows with PowerShell 7+:

```sh
pwsh -NoProfile -File scripts/test-packaging.ps1
pwsh -NoProfile -File scripts/verify-release.ps1
```

The packaging gate tests staging, deterministic ZIPs, checksums, rollback, path/link rejection, and isolated installation. These gates use offline model fixtures and need no paid model calls. Run `dotnet run --project src/MikiRhino.Benchmarks -c Release -- --offline --out artifacts/benchmarks` for a standalone scorecard. Fixture tokens and timings are not live provider or competitor performance measurements.

## Native Rhino verification

Before signing off a release, install each target on its matching Windows Rhino version and record the actual Rhino build and package checksum. Run `MikiRhinoSelfTest` in a clean, empty document and retain its seven-check JSON/Markdown report. Inspect the full report, including failures or skipped checks.

Complete a real document walkthrough: open the docked panel, configure BYOK without exposing a key, inspect geometry, preview a change while navigating the viewport, approve a commit, and verify readback and undo. Check stale-preview invalidation after a manual edit and cancellation after an earlier committed batch. Exercise Grasshopper solves, drawing/PDF appearance, viewport captures, and MCP initialization/read-only/write approval in each client for which compatibility is claimed. Exported files and external script effects have separate recovery boundaries from CAD undo.

Portable tests and the self-test each cover part of this evidence. Record native observations separately, including anything not exercised. Do not mark macOS support complete from Keychain contract tests or Windows builds.

## Pull request checklist

- Link one spec; summarize the problem, changes, and resulting behavior.
- Include the exact verification commands, verbatim result summaries, and `git diff --stat`, as required by [AGENTS.md](AGENTS.md).
- Keep assertions and security/license gates intact. Explain failures and untested native behavior; never turn missing evidence into a pass.
- Include focused tests when behavior changes and screenshots only for UI changes that need visual review. Remove keys, Bearer tokens, private models, and identifying local paths from attachments.
- Keep source, manifest, documentation, and target versions consistent. Check the final commit that will be reviewed.

## License and dependency hygiene

Contributions are distributed under the repository's [MIT license](LICENSE). Contribute only code and assets you have permission to share, preserve attribution and notices, and identify new dependencies in the PR.

Use **MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, or ISC** for new in-process/runtime dependencies. GPL/AGPL dependencies are prohibited. The release gate enforces explicit NuGet and npm allowlists (including the existing npm MIT-0 allowance); an architectural allowance is not permission to bypass those checks. The optional external IFC runtime has its own provenance and license policy and must remain separate from the core plugin.

## Release workflow

The [Release workflow](.github/workflows/release.yml) builds the exact checked-out source version. `release_version`, when supplied to **Run workflow**, verifies that version; it does not change the `.csproj` or Yak manifest. A pushed tag must be exactly `v<project-version>`, with the manifest matching the project, or the job fails before packaging.

| Trigger | Result |
|---|---|
| PR changing `release.yml` | Full Windows gates, native Yak packaging, and downloadable Actions artifacts |
| `workflow_dispatch` | The same dry run, even when run on a tag; no GitHub Release is created |
| Push of a matching `v*` tag | The same gates and assets, followed by a **draft** GitHub Release with generated notes |

The Windows build job has read-only repository permission. A separate tag-only job receives `contents: write`, verifies downloaded asset hashes and the remote tag's commit, and uses `gh release create --draft --generate-notes --verify-tag`. An existing release is not overwritten. The workflow neither publishes a public release nor uploads to Yak servers. The [GitHub CLI release reference](https://cli.github.com/manual/gh_release_create) documents these flags.

The official [.NET 8 Yak 0.15.1 download](https://files.mcneel.com/yak/tools/0.15.1/win-x64/yak.exe) is listed in [McNeel's CLI reference](https://developer.rhino3d.com/en/guides/yak/yak-cli-reference/#downloads). Its pinned SHA-256, measured from that exact HTTPS download, is:

```text
9a4356bb1d95e2c7fd6131818e1fb817aff51249f4d27fc5aba34dbe8ba7b52e
```

This is a repository pin measured from the official binary, not a separately published McNeel checksum. Update the URL and digest together in a reviewed change after obtaining the intended official binary. A download or hash failure stops every release/dry run; there is no unverified fallback.

Each target contributes one `.yak`, one deterministic staged `.zip`, and two matching `.sha256` sidecars. The flat `release-assets/` folder also contains `SHA256SUMS.txt`, covering those eight files. A maintainer reviews the draft, checksum evidence, generated notes, and native UAT before publication. Yak and Food4Rhino submission remain separate maintainer actions. See [listing guidance](docs/FOOD4RHINO.md).
