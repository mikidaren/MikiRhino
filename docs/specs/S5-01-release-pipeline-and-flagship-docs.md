# Spec S5-01: Automated `v0.2.0` Yak/GitHub Release Workflow & Flagship Open-Source Docs

**Status**: Ready for ChatGPT Cloud (Sprint 5 — Wave 1, parallel with `S5-02`)  
**Dependencies**: Milestone 4 merged on `main`  
**Target PR Scope**: `.github/workflows/release.yml`, `README.md`, `CONTRIBUTING.md`, `SECURITY.md`, `CHANGELOG.md`.

---

## 1. Objective

Equip `mikidaren/MikiRhino` for public international open-source distribution on GitHub Releases, Rhino PackageManager (Yak), and Food4Rhino:
1. **Automated Tag Release Workflow (`.github/workflows/release.yml`)**: Runs full release gates (`scripts/verify-release.ps1` + `scripts/test-packaging.ps1`), builds `rh8` & `rh9` staged ZIP archives and `.yak` packages using official pinned McNeel Yak CLI on `windows-latest`, generates combined `SHA256SUMS.txt`, and publishes a Draft GitHub Release on `v*` tags (with `workflow_dispatch` dry-run support).
2. **Flagship Open-Source Documentation**: Upgrade `README.md` to international launch standards and add `CONTRIBUTING.md`, `SECURITY.md`, and `CHANGELOG.md`.

---

## 2. Out of Scope

- Do NOT modify any `.cs`, `.csproj`, or `ui/` source files.
- Do NOT auto-publish a non-draft public release or push directly to McNeel Yak servers from CI (CI prepares signed/checksummed Draft GitHub Releases ready for maintainer sign-off).

---

## 3. Exact Requirements

### 3.1 Release Workflow (`.github/workflows/release.yml`)
- Triggers: `push.tags: ["v*"]` and `workflow_dispatch` (with optional `release_version` input).
- Job (`release` on `windows-latest`):
  - Checks out repo, sets up `.NET 8.0.x` and Node `22`.
  - Runs `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-packaging.ps1`.
  - Runs `powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-release.ps1`.
  - Downloads official McNeel Yak CLI (`yak.exe`, pinned official download URL + explicit SHA-256 verification before execution, OR cleanly skips `.yak` step only on PR/dry-run if unavailable — wait: for `v*` release workflow, download official Yak CLI zip/exe and verify its SHA-256!).
  - Executes `scripts/build-yak.ps1 -RhinoTarget rh8` and `-RhinoTarget rh9` passing `-YakPath`.
  - Collects `.yak`, `.zip`, and `.sha256` artifacts into a flat `release-assets/` folder, writes `release-assets/SHA256SUMS.txt`, uploads GitHub Actions artifacts, and when triggered by `v*` tag (`startsWith(github.ref, 'refs/tags/v')`), creates a **Draft** GitHub Release (`gh release create ... --draft --generate-notes`) attaching all `release-assets/*` files.
  - Note: Verify workflow YAML syntax cleanly.

### 3.2 Flagship Documentation
1. **`README.md`** (International English-first + concise Chinese summary):
   - Status badges (CI workflow badge, MIT License, Rhino 8.20+ & 9.0 Windows).
   - Crisp positioning ("The Open, Deterministic AI Design Workspace for Rhino & Grasshopper — CAD's Cursor / Claude Code") + comparison table vs closed SaaS CAD copilots.
   - 30-second Quickstart (Install `.yak` / `install-local.ps1`, run `MikiRhino`, BYOK config for OpenAI / Anthropic / Gemini / Magpie).
   - Built-in Slash Commands & Tools table (`/sync`, `/drawing`, `/grasshopper`, `/openbim`, `/render`, `/audit`).
   - Built-in Loopback MCP Server snippet (`MikiRhinoMcpStart` -> Claude Desktop / Cursor / Antigravity).
   - Miki Skills (`SKILL.md`) overview & 5-layer architecture link.
2. **`CONTRIBUTING.md`**: Spec-driven workflow (`AGENTS.md`), local Windows/Ubuntu build & test commands (`dotnet test`, `npm test`, `verify-release.ps1`), PR & license hygiene rules (MIT/Apache/BSD/ISC only).
3. **`SECURITY.md`**: Security architecture summary (DPAPI / macOS Keychain, loopback-only HTTP + Bearer `FixedTimeEquals`, HTTPS remote enforcement, non-bypassable `SafetyGate`, responsible vulnerability reporting).
4. **`CHANGELOG.md`**: Structured `v0.2.0` release notes covering Milestones 0–4.

---

## 4. Definition of Done

```bash
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-packaging.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/verify-release.ps1
```
All CI checks, packaging gates, and release gates pass with 0 warnings and 0 errors.
