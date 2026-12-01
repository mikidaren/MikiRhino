# MikiRhino Product Roadmap

**Vision**: Build the global open-core standard for AI-native CAD & BIM collaboration in Rhino and Grasshopper — combining commercial-grade UX (parity with Reer AI) with BYOK sovereignty, deterministic geometry verification, and an open Miki Skills ecosystem.

---

## Commercialization & Open-Core Boundary

- **Open Source (MIT)**: Core Rhino plugin, In-Process CAD Host, Multi-Provider BYOK router, Miki Skills runtime, built-in productivity skills (`/sync`, `/drawing`, `/audit`), and core OpenBIM verification.
- **Future Commercial Pro Tier (Optional, Never Locks Core)**: Specialized firm-grade BIM/code-compliance skill packs, team skill-registry sync, and enterprise deployment/support.

---

## Milestones

### Milestone 0 — Clean Foundation & Cloud-Verified Core (Sprint 1 — Completed)
- [x] Initialize `mikidaren/MikiRhino` with `AGENTS.md`, `ARCHITECTURE.md`, and offline `legacy-invariants.md`.
- [x] **S1-01**: Solution scaffold, `MikiRhino.Core` (`ISecretStore`, endpoint security) & `MikiRhino.Providers` (OpenAI, Anthropic + Prompt Cache, Gemini, Magpie preset) — `PR #6` (127 tests).
- [x] **S1-02**: `MikiRhino.Agent` (`ModelingSession`, `ProjectWorkflow`, `ModelingContextProjection`, `ModelingRunMeter`, `SafetyGate`) — `PR #8` (75 tests).
- [x] **S1-03**: `MikiRhino.Skills` open `SKILL.md` engine + initial built-in skills (`/sync`, `/drawing`, `/audit`) — `PR #9` (97 tests).
- [x] **S1-04**: Modular Vite + TypeScript single-file embedded panel UI with full `en` / `zh-CN` i18n, slash-command palette, diff inspector, and token meter — `PR #7` (50 Vitest tests).
- [x] **S1-05**: `MikiRhino.Host.Abstractions` & `MikiRhino.Plugin` (Rhino 8 & Rhino 9 dual-target In-Process Tool Host via `RhinoTarget=rh8|rh9`, atomic `UndoRecord`, `DisplayConduit` preview scaffold) — `PR #10` (61 host tests; 360/360 .NET + 50/50 Vitest green on Ubuntu & Windows).

**Exit Gate**: Passed in CI and local Windows verification (`rh8` & `rh9` Release builds, 0 warnings, 360 .NET + 50 Vitest tests passing). Live Rhino 8/9 host smoke test moves into Milestone 1.

### Milestone 1 — Rhino 8 & 9 Production Reliability (Sprint 2 Wave 1: `S2-01`)
- [ ] **S2-01**: Non-modal docked preview UX (remove modal dialog lock so viewport orbit/zoom stays live), Rhino 8.21+ / 9.0 NuGet alignment, Python skill execution bridge, and `scripts/build-yak.ps1` + `scripts/install-local.ps1`.
- [ ] Live Windows integration testing in both **Rhino 8 (8.20+)** and **Rhino 9** (selection, layer audits, exact NURBS/Brep creation, viewport capture, `DisplayConduit` diff highlighting).
- [ ] Single-turn atomic `Ctrl+Z` verification across multi-tool edits in Rhino 8 and Rhino 9.
- [ ] macOS `ISecretStore` (Keychain) and Eto WebView verification prep.

**Exit Gate**: Same codebase produces validated `.yak` packages verified live on both Rhino 8 and Rhino 9 Windows with zero regressions.

### Milestone 2 — Reer AI Functional Parity (Sprint 2 Wave 2: `S2-02` – `S2-04`)
- [ ] **S2-02 (`/sync`)**: Batch layer normalization, duplicate block consolidation, naming rules, GFA & window-to-wall ratio (WWR) calculations with viewport violation highlighting (`MikiRhino.Tools.Sync`).
- [ ] **S2-03 (`/drawing`)**: Automated `ClippingPlane` / section generation, `Make2D` layer sorting, line weights/fills, `Layout` + `DetailView` composition, and vector PDF export (`MikiRhino.Tools.Drawing`).
- [ ] **S2-04 (`/grasshopper`)**: Inspect `.ghx` / active `.gh` definitions, read component errors, adjust sliders/panels safely, patch script components, and bind GH-as-Skill workflows (`MikiRhino.Tools.Grasshopper`).
- [ ] **Miki Skills Community Pack**: Hot-reload project `.miki-rhino/skills/` and user skills; publish starter skill templates.

**Exit Gate**: End-to-end recorded demos on real architectural `.3dm` models covering all four workflows with readback acceptance.

### Milestone 3 — Differentiation & Global Launch
- [ ] **Generalized Architectural & Spatial Reviewer**: Multi-storey circulation, door-clearance, clash, and program-area verification integrated with `Miki-GrasshopperWarehouse`.
- [ ] **Compliant Optional IFC4 Add-on**: Controlled OCC-only (non-GPL) offline runtime downloaded on demand for verified IFC4 export & readback.
- [ ] **Multi-File Project Context & `/render`**: Link external `.3dm` references + reference images; viewport render/material batch workflows.
- [ ] **Global Distribution & Benchmark**: Publish on Rhino PackageManager (`Yak`) and Food4Rhino; release a reproducible **MikiRhino vs. Reer AI** blind benchmark report.
