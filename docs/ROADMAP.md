# MikiRhino Product Roadmap

**Vision**: Build the global open-core standard for AI-native CAD & BIM collaboration in Rhino and Grasshopper — combining commercial-grade UX (parity with Reer AI) with BYOK sovereignty, deterministic geometry verification, and an open Miki Skills ecosystem.

---

## Commercialization & Open-Core Boundary

- **Open Source (MIT)**: Core Rhino plugin, In-Process CAD Host, Multi-Provider BYOK router, Miki Skills runtime, built-in productivity skills (`/sync`, `/drawing`, `/audit`), and core OpenBIM verification.
- **Future Commercial Pro Tier (Optional, Never Locks Core)**: Specialized firm-grade BIM/code-compliance skill packs, team skill-registry sync, and enterprise deployment/support.

---

## Milestones

### Milestone 0 — Clean Foundation & Cloud-Verified Core (Sprint 1)
- [x] Initialize `mikidaren/MikiRhino` with `AGENTS.md`, `ARCHITECTURE.md`, and offline `legacy-invariants.md`.
- [ ] **S1-01**: Solution scaffold, `MikiRhino.Core` (`ISecretStore`, endpoint security) & `MikiRhino.Providers` (OpenAI, Anthropic + Prompt Cache, Gemini, Magpie preset).
- [ ] **S1-02**: `MikiRhino.Agent` (`ModelingSession`, `ProjectWorkflow`, `ModelingContextProjection`, `ModelingRunMeter`, `SafetyGate`).
- [ ] **S1-03**: `MikiRhino.Skills` open `SKILL.md` engine + initial built-in skills (`/sync`, `/drawing`, `/audit`).
- [ ] **S1-04**: Modular Vite + TypeScript single-file embedded panel UI with full `en` / `zh-CN` i18n, slash-command palette, diff inspector, and token meter.
- [ ] **S1-05**: `MikiRhino.Host.Abstractions` & `MikiRhino.Plugin` (Rhino 8 & Rhino 9 dual-target In-Process Tool Host via `RhinoTarget=rh8|rh9`, atomic `UndoRecord`, `DisplayConduit` preview scaffold).

**Exit Gate**: Full solution builds (`rh8` default and `-p:RhinoTarget=rh9`) and passes all unit/UI tests in CI; `.rhp` loads cleanly in both local Rhino 8 and Rhino 9 on Windows without `RhinoAI` or `_MCPStart`.

### Milestone 1 — Rhino 8 & 9 Production Reliability
- [ ] Live Windows integration testing in both **Rhino 8** and **Rhino 9** (selection, layer audits, exact NURBS/Brep creation, viewport capture, `DisplayConduit` diff highlighting).
- [ ] Single-turn atomic `Ctrl+Z` verification across multi-tool edits in Rhino 8 and Rhino 9.
- [ ] Dual `.yak` packaging script & automated release verification for Rhino 8 and Rhino 9.
- [ ] macOS `ISecretStore` (Keychain) and Eto WebView verification prep.

**Exit Gate**: Same codebase produces validated `.yak` packages verified live on both Rhino 8 and Rhino 9 Windows with zero regressions.

### Milestone 2 — Reer AI Functional Parity (Daily AEC Workflows)
- [ ] **`/sync`**: Batch layer normalization, duplicate block consolidation, naming rules, GFA & window-to-wall ratio (WWR) calculations with viewport violation highlighting.
- [ ] **`/drawing`**: Automated `ClippingPlane` / section generation, `Make2D` layer sorting, line weights/fills, `Layout` + `DetailView` composition, and vector PDF export.
- [ ] **`/grasshopper`**: Inspect active `.gh` definitions, read component errors, adjust sliders/panels safely, and generate/patch GH Python/C# script components.
- [ ] **Miki Skills Community Pack**: Hot-reload project `.miki-rhino/skills/` and user skills; publish starter skill templates.

**Exit Gate**: End-to-end recorded demos on real architectural `.3dm` models covering all four workflows with readback acceptance.

### Milestone 3 — Differentiation & Global Launch
- [ ] **Generalized Architectural & Spatial Reviewer**: Multi-storey circulation, door-clearance, clash, and program-area verification integrated with `Miki-GrasshopperWarehouse`.
- [ ] **Compliant Optional IFC4 Add-on**: Controlled OCC-only (non-GPL) offline runtime downloaded on demand for verified IFC4 export & readback.
- [ ] **Multi-File Project Context & `/render`**: Link external `.3dm` references + reference images; viewport render/material batch workflows.
- [ ] **Global Distribution & Benchmark**: Publish on Rhino PackageManager (`Yak`) and Food4Rhino; release a reproducible **MikiRhino vs. Reer AI** blind benchmark report.
